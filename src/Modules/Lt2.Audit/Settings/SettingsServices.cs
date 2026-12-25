using System.Text.Json;
using Lt2.Audit.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Caching.Memory;

namespace Lt2.Audit.Settings;

/// <summary>
/// Reads settings with a short in-memory cache of the typed value (parsed once per key, not per read); a missing row means
/// the design default. Components of one page render concurrently in the same scope and may all miss the cache at once, so
/// reads of the scoped context take turns, and a read that waited finds the value the one before it cached.
/// </summary>
internal sealed class SettingsReader(AuditDb db, IMemoryCache cache) : ISettings, IDisposable
{
    internal static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim _gate = new(1, 1);

    internal static string CacheKey(string name) => "setting:" + name;

    public async Task<T> GetAsync<T>(SettingKey<T> key, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        var cacheKey = CacheKey(key.Name);
        if (cache.TryGetValue(cacheKey, out Cached<T>? cached) && cached is not null)
        {
            return cached.Value;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (cache.TryGetValue(cacheKey, out cached) && cached is not null)
            {
                return cached.Value;
            }

            return await StoredAsync(key, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<T> GetCommittedAsync<T>(SettingKey<T> key, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await StoredAsync(key, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    /// <summary>The value in the database, kept in the cache for the reads after this one. Under the gate.</summary>
    private async Task<T> StoredAsync<T>(SettingKey<T> key, CancellationToken cancellationToken)
    {
        var raw = await db.Settings.AsNoTracking()
            .Where(s => s.Key == key.Name)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken);
        var value = Read(key, raw);
        cache.Set(CacheKey(key.Name), new Cached<T>(value), CacheDuration);
        return value;
    }

    private static T Read<T>(SettingKey<T> key, string? raw)
    {
        if (raw is null)
        {
            return key.Default;
        }

        using var document = JsonDocument.Parse(raw);
        return key.TryRead(document.RootElement, out var value) ? value : key.Default;
    }

    /// <summary>A setting's typed value in the cache; every setting's type is immutable (bool, int, decimal, string).</summary>
    private sealed record Cached<T>(T Value);
}

internal sealed class SettingsAdministration(AuditDb db, IAuditLog audit, IMemoryCache cache, IEnumerable<ISettingEffect> effects, TimeProvider clock)
    : ISettingsAdministration
{
    /// <summary>The advisory lock every change of a setting holds until it is committed.</summary>
    private const string ChangeLock = "lt2.settings";

    public async Task<IReadOnlyList<SettingValue>> ListAsync(CancellationToken cancellationToken)
    {
        var rows = await db.Settings.AsNoTracking().ToDictionaryAsync(s => s.Key, cancellationToken);
        return SettingKeys.All
            .Select(k => rows.TryGetValue(k.Name, out var row)
                ? new SettingValue(k.Name, Parse(row.Value), row.ChangedBy, row.ChangedAt)
                : new SettingValue(k.Name, k.DefaultValue, null, null))
            .ToList();
    }

    public async Task<Result<SettingValue>> UpdateAsync(
        string key,
        JsonElement value,
        Guid actorUserId,
        string actorRole,
        string? ipHash,
        CancellationToken cancellationToken)
    {
        var definition = SettingKeys.Find(key);
        if (definition is null)
        {
            return Error.NotFound("setting.unknown");
        }

        if (!definition.IsValid(value))
        {
            return Error.Validation("setting.invalid", "value");
        }

        var applied = await ApplyAsync(definition, value, actorUserId, actorRole, ipHash, onlyIfDifferent: false, cancellationToken);
        return applied.IsSuccess ? applied.Value! : applied.Error!;
    }

    public async Task<Result<bool>> SetAsServerAsync(string key, JsonElement value, string actorRole, CancellationToken cancellationToken)
    {
        var definition = SettingKeys.Find(key);
        if (definition is null)
        {
            return Error.NotFound("setting.unknown");
        }

        if (!definition.IsValid(value))
        {
            return Error.Validation("setting.invalid", "value");
        }

        var applied = await ApplyAsync(definition, value, null, actorRole, null, onlyIfDifferent: true, cancellationToken);
        return applied.IsSuccess ? applied.Value is not null : applied.Error!;
    }

    private async Task<T> StoredAsync<T>(SettingKey<T> key, CancellationToken cancellationToken) =>
        await db.Settings.AsNoTracking().Where(s => s.Key == key.Name).Select(s => s.Value).FirstOrDefaultAsync(cancellationToken) is { } raw && key.TryRead(Parse(raw), out var value)
            ? value
            : key.Default;

    /// <summary>
    /// Writes the value, its audit entry and its effects in one transaction; with <paramref name="onlyIfDifferent"/>, a value already
    /// stored writes nothing (null). Settings change one at a time, and those that hold only together (design 6.2) are read after the
    /// lock, not from the cache: two administrators cannot each pass the check on what the other is changing.
    /// </summary>
    private async Task<Result<SettingValue?>> ApplyAsync(
        ISettingKey definition, JsonElement value, Guid? actorUserId, string actorRole, string? ipHash, bool onlyIfDifferent, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({ChangeLock}, 0))", cancellationToken);
        if (SettingKeys.Conflict(
                definition.Name, value, await StoredAsync(SettingKeys.IdentityEnabled, cancellationToken), await StoredAsync(SettingKeys.IdentityRepresentativesFrom, cancellationToken)) is { } conflict)
        {
            return Error.Conflict(conflict);
        }

        var row = await db.Settings.FirstOrDefaultAsync(s => s.Key == definition.Name, cancellationToken);
        if (onlyIfDifferent && row is not null && JsonElement.DeepEquals(Parse(row.Value), value))
        {
            return Result<SettingValue?>.Success(null);
        }

        var previous = row?.Value ?? definition.DefaultValue.GetRawText();
        if (row is null)
        {
            row = new Setting { Key = definition.Name };
            db.Settings.Add(row);
        }

        row.Value = value.GetRawText();
        row.ChangedBy = actorUserId;
        row.ChangedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);

        var details = JsonSerializer.SerializeToElement(
            new { from = Parse(previous), to = value },
            JsonSerializerOptions.Web);
        await audit.WriteAsync(
            new AuditEntry("setting.changed", actorUserId, actorRole, definition.Name, details, ipHash),
            transaction.GetDbTransaction(),
            cancellationToken);
        if (!JsonElement.DeepEquals(Parse(previous), value))
        {
            foreach (var effect in effects)
            {
                await effect.ChangedAsync(definition.Name, value, transaction.GetDbTransaction(), cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);

        cache.Remove(SettingsReader.CacheKey(definition.Name));
        return new SettingValue(definition.Name, value, row.ChangedBy, row.ChangedAt);
    }

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
