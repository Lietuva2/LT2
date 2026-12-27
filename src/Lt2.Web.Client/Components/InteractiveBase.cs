using FluentValidation.Results;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Me;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Localization;
using Microsoft.JSInterop;

namespace Lt2.Web.Client.Components;

/// <summary>
/// What every interactive component shares (design 6.4, <c>AGENTS.md</c> "islands"): one action at a time, controls
/// disabled until WebAssembly has taken over the prerendered markup (anything typed before would be lost), a message for
/// every failure, field errors under their fields, and whether the person is signed in. <typeparamref name="TText"/> is
/// the marker of the resource file the component's texts are in.
/// </summary>
public abstract class InteractiveBase<TText> : ComponentBase
{
    [Inject]
    protected IStringLocalizer<TText> L { get; set; } = default!;

    [CascadingParameter]
    private Task<AuthenticationState>? AuthState { get; set; }

    /// <summary>The shared texts: the note that a form's fields were refused (design 8.16.6).</summary>
    [Inject]
    private IStringLocalizer<UiText> Ui { get; set; } = default!;

    /// <summary>
    /// Whether refused fields also bring the general note "Pataisykite pažymėtus laukus." (design 8.16.6): it floats, so a
    /// press of a button below a long form says that something above it needs fixing. Off where the note stays in place
    /// beside its one field (the sign-in steps).
    /// </summary>
    protected virtual bool NoteForFieldErrors => true;

    /// <summary>For the one refusal that leads elsewhere: <c>terms.required</c> (design 8.22.2).</summary>
    [Inject]
    private NavigationManager TermsNavigation { get; set; } = default!;

    protected bool Busy { get; private set; }

    protected string? Message { get; set; }

    protected string? Info { get; set; }

    protected IReadOnlyDictionary<string, string[]> Errors { get; set; } = NoErrors();

    protected bool Locked => Busy || !RendererInfo.IsInteractive;

    /// <summary>Whether the page is rendered for a signed-in session (the server still checks every call).</summary>
    protected async Task<bool> IsSignedInAsync() => AuthState is not null && (await AuthState).User.Identity?.IsAuthenticated == true;

    protected static IReadOnlyDictionary<string, string[]> NoErrors() => new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Runs one action with the controls locked; a network, reading or browser failure becomes the message.</summary>
    protected async Task RunAsync(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        ClearMessages();
        Busy = true;
        try
        {
            await action();
        }
        catch (HttpRequestException)
        {
            Message = L["Error.Network"];
        }
        catch (OperationCanceledException)
        {
            // An HttpClient timeout is a cancellation; an island owns no cancellation of its own actions.
            Message = L["Error.Network"];
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException or JSException)
        {
            Message = L["Error.Generic"];
        }
        finally
        {
            Busy = false;
        }

        if (Message is null && Errors.Count == 0)
        {
            // Design 8.16.6: an error said elsewhere on the page stays until the next action, whichever part of the page it is in.
            Messages.HideErrors();
        }
    }

    /// <summary>
    /// A read when the island starts (<c>OnInitializedAsync</c>). In the browser a read lost on the network, timed out (a
    /// cancellation) or unreadable is answered as a failed call whose detail is the network message, shown in the island's
    /// message at once, instead of ending in Blazor's error bar: the island keeps what it has (what the server carried, or
    /// nothing new). On the server every failure passes: a read stopped with its request ends the render
    /// (<c>RequestCancellation</c>), never a page rendered without its data.
    /// </summary>
    protected async Task<ApiResult<T>> StartReadAsync<T>(Func<Task<ApiResult<T>>> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        var failure = await StartFailureAsync(read);
        return failure.Result ?? ApiResult<T>.Fail(new ApiProblem { Code = StartReadFailed, Detail = failure.Message });
    }

    /// <summary>A start read of something else than one call (several calls gathered): null on such a failure, said as above.</summary>
    protected async Task<T?> StartReadOrNullAsync<T>(Func<Task<T>> read)
        where T : class?
    {
        ArgumentNullException.ThrowIfNull(read);
        return (await StartFailureAsync(read)).Result;
    }

    /// <summary>The code of a failed start read's answer: it never reached the server, or got no answer in time.</summary>
    protected const string StartReadFailed = "client.unreachable";

    private async Task<(T? Result, string? Message)> StartFailureAsync<T>(Func<Task<T>> read)
    {
        if (!RendererInfo.IsInteractive)
        {
            return (await read(), null);
        }

        try
        {
            return (await read(), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            Message = L["Error.Network"];
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException)
        {
            Message = L["Error.Generic"];
        }

        return (default, Message);
    }

    protected void ClearMessages()
    {
        Message = null;
        Info = null;
        Errors = NoErrors();
    }

    /// <summary>
    /// A form opened, closed or answered differently: its refused fields and the note about them go together (design 8.16.6).
    /// A confirmation said meanwhile stays.
    /// </summary>
    protected void ClearErrors()
    {
        Message = null;
        Errors = NoErrors();
    }

    /// <summary>True when the call succeeded; otherwise shows its problem (see <see cref="Show"/>) and returns false.</summary>
    protected bool Succeeded(ApiResult result, params string[] fields)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.IsSuccess)
        {
            return true;
        }

        Show(result.Problem, fields);
        return false;
    }

    /// <summary>
    /// Shows a failed answer: errors about the given fields under those fields, every other error in the note, so no
    /// refusal is ever silent; without field errors, the problem's detail or a general message.
    /// </summary>
    protected void Show(ApiProblem? problem, params string[] fields)
    {
        // Design 8.22.2: a member who has not accepted the terms in force is shown the acceptance screen, which brings them
        // back here, instead of each island failing its writes one by one. The message stays in case the browser stays.
        if (problem?.Code == "terms.required")
        {
            Message = problem.Detail ?? L["Error.Generic"];
            // Without the "#" part: a page's secret there (a token, design 6.8) must not go into the acceptance link's query.
            var here = "/" + TermsNavigation.ToBaseRelativePath(TermsNavigation.Uri).Split('#')[0];
            TermsNavigation.NavigateTo(TermsText.AcceptanceLink(here), forceLoad: true);
            return;
        }

        if (problem?.Errors is { Count: > 0 } errors)
        {
            Errors = errors.Where(e => fields.Contains(e.Key, StringComparer.OrdinalIgnoreCase))
                .ToDictionary(e => e.Key, e => e.Value, StringComparer.OrdinalIgnoreCase);
            var unseen = errors.Where(e => !fields.Contains(e.Key, StringComparer.OrdinalIgnoreCase)).SelectMany(e => e.Value).Distinct().ToList();
            if (unseen.Count > 0)
            {
                Message = string.Join(" ", unseen);
            }

            NoteFieldErrors();
            return;
        }

        Message = problem?.Detail ?? L["Error.Generic"];
    }

    /// <summary>The errors the shared validator found before sending, under their fields (camelCase, as the server names them).</summary>
    protected bool Valid(ValidationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.IsValid)
        {
            return true;
        }

        Errors = result.Errors
            .GroupBy(e => char.ToLowerInvariant(e.PropertyName[0]) + e.PropertyName[1..], StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray(), StringComparer.OrdinalIgnoreCase);
        NoteFieldErrors();
        return false;
    }

    /// <summary>One error for one field, set by the form itself.</summary>
    protected void FieldFails(string field, string message)
    {
        Errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) { [field] = [message] };
        NoteFieldErrors();
    }

    /// <summary>The general note beside refused fields, unless a note is already said (see <see cref="NoteForFieldErrors"/>).</summary>
    private void NoteFieldErrors()
    {
        if (NoteForFieldErrors && Errors.Count > 0)
        {
            Message ??= Ui["Error.Fields"];
        }
    }

    /// <summary><c>field--error</c> while the field has an error.</summary>
    protected string ErrorClass(string field) => Errors.ContainsKey(field) ? "field--error" : "";

    /// <summary><c>aria-invalid</c> while the field has an error, none otherwise.</summary>
    protected string? Invalid(string field) => Errors.ContainsKey(field) ? "true" : null;

    /// <summary>
    /// <c>aria-describedby</c> of an input: its hints, and its error line (<see cref="FieldError"/> with <c>For</c> = the
    /// input's id) while there is one; none when there is nothing to point at.
    /// </summary>
    protected string? DescribedBy(string field, string inputId, params string[] hints)
    {
        var ids = hints.Where(h => !string.IsNullOrEmpty(h)).ToList();
        if (Errors.ContainsKey(field))
        {
            ids.Add(FieldError.IdFor(inputId));
        }

        return ids.Count == 0 ? null : string.Join(" ", ids);
    }
}
