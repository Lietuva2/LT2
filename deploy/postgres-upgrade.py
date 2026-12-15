#!/usr/bin/env python3
"""Lietuva 2.0: copy the database from the PostgreSQL 17 volume into the PostgreSQL 19 one (README.md, "Upgrading
PostgreSQL").

Up to PostgreSQL 17, compose.yaml kept the cluster in the volume `postgres_data`, mounted at /var/lib/postgresql/data.
From 19 it is the volume `postgresql`, mounted at /var/lib/postgresql (postgres:18 and later refuse the old path). This
script moves the `lt2` database across by dump and restore, which also rebuilds every index against the new image's
collation library:

  1. stops the services that use the database (web, worker, seimas-standin) and the compose `postgres`;
  2. starts a throwaway postgres:17 container, with no network, on the old volume; counts the rows of every table and
     writes the roles (pg_dumpall --globals-only) and the database (pg_dump --format=custom --create) to --backup-dir;
  3. starts the compose `postgres` (19, on the new volume) and checks that its `lt2` holds no tables (with
     --replace-new it may: that database is dropped, the old volume being the copy that counts);
  4. restores the roles and the database (owner, grants and settings with it), runs ANALYZE, counts the rows again and
     compares; any difference stops the script;
  5. starts again the services it stopped.

The old volume is never written to and never removed: going back is the previous compose file's `postgres` on it.
Remove it by hand (`docker volume rm <project>_postgres_data`) once the new one has run for a while.

Run from the repository's root (or the deployed app's), with the compose arguments the stack uses after `--`:

  python deploy/postgres-upgrade.py --backup-dir ../pg-upgrade -- -f deploy/compose.yaml
  python3 deploy/postgres-upgrade.py --backup-dir /opt/lt2/db-dumps -- \\
      --env-file /opt/lt2/lt2.env -f deploy/compose.yaml -f deploy/compose.shared-proxy.yaml

Only the Python standard library and the docker CLI; runs unchanged on Windows and Linux.
"""

from __future__ import annotations

import argparse
import datetime as dt
import json
import os
import pathlib
import subprocess
import sys
import time

OLD_IMAGE = "postgres:17"
OLD_VOLUME = "postgres_data"
NEW_MAJOR = 19
DATABASE = "lt2"
# The services that hold connections to the database; whichever of them run are stopped and started again.
DATABASE_CLIENTS = ["web", "worker", "seimas-standin"]
TEMP_CONTAINER = "lt2-postgres17-upgrade"

COUNT_ROWS = r"""
SELECT format('%I.%I', table_schema, table_name) || ' ' ||
       (xpath('/row/c/text()', query_to_xml(format('SELECT count(*) AS c FROM %I.%I', table_schema, table_name),
                                            false, true, '')))[1]::text
FROM information_schema.tables
WHERE table_type = 'BASE TABLE' AND table_schema NOT IN ('pg_catalog', 'information_schema')
ORDER BY 1;
"""

TABLE_COUNT = (
    "SELECT count(*) FROM information_schema.tables "
    "WHERE table_type = 'BASE TABLE' AND table_schema NOT IN ('pg_catalog', 'information_schema');"
)


def log(message: str) -> None:
    print(f"{dt.datetime.now(dt.timezone.utc):%H:%M:%S} {message}", flush=True)


def fail(message: str) -> None:
    log(f"FAILED: {message}")
    sys.exit(1)


def run(args: list[str], *, stdin=None, stdout=None, check: bool = True, capture: bool = False) -> str:
    result = subprocess.run(
        args,
        stdin=stdin,
        stdout=subprocess.PIPE if capture else stdout,
        stderr=None,
        check=False,
    )
    if check and result.returncode != 0:
        fail(f"{' '.join(args[:4])} … exited with {result.returncode}")
    return result.stdout.decode("utf-8").strip() if capture else ""


class Compose:
    def __init__(self, arguments: list[str]):
        self.arguments = arguments

    def __call__(self, *args: str, **kwargs) -> str:
        return run(["docker", "compose", *self.arguments, *args], **kwargs)

    def config(self) -> dict:
        return json.loads(self("config", "--format", "json", capture=True))

    def container(self, service: str) -> str:
        return self("ps", "-q", service, capture=True)

    def running(self) -> list[str]:
        return self("ps", "--services", "--status", "running", capture=True).split()


def psql(container: str, sql: str, database: str = DATABASE) -> str:
    return run(
        ["docker", "exec", container, "psql", "-U", "postgres", "-d", database, "-X", "-q", "-A", "-t",
         "-v", "ON_ERROR_STOP=1", "-c", sql],
        capture=True,
    )


def wait_ready(container: str, what: str) -> None:
    # Over TCP, not the socket: on a first start the image's entrypoint runs a socket-only server while it initialises,
    # then restarts it; only the real server listens on 127.0.0.1. pg_isready needs no password.
    for _ in range(90):
        if subprocess.run(
            ["docker", "exec", container, "pg_isready", "-h", "127.0.0.1", "-U", "postgres", "-q"],
            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, check=False,
        ).returncode == 0:
            return
        time.sleep(1)
    fail(f"{what} did not become ready within 90 s")


def server_major(container: str) -> int:
    return int(psql(container, "SHOW server_version_num;")) // 10000


def counts(container: str) -> dict[str, str]:
    lines = psql(container, COUNT_ROWS).splitlines()
    return dict(line.rsplit(" ", 1) for line in lines if line)


def globals_without_superuser(dump: str) -> str:
    """The roles, less the bootstrap superuser `postgres`, which the new cluster already has (password from the
    same secret); a role that exists already is not an error."""
    kept = []
    for line in dump.splitlines():
        if line.startswith(("CREATE ROLE postgres;", "ALTER ROLE postgres WITH ")):
            continue
        if line.startswith("CREATE ROLE ") and line.endswith(";"):
            # A role the migrator already made in the new cluster (--replace-new) is kept; the ALTER ROLE after it
            # sets the same attributes and password either way.
            line = f"DO $$ BEGIN {line} EXCEPTION WHEN duplicate_object THEN NULL; END $$;"
        kept.append(line)
    return "\n".join(kept) + "\n"


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--backup-dir", required=True, type=pathlib.Path,
                        help="where the roles, the dump and the row counts are written (made if missing)")
    parser.add_argument("--replace-new", action="store_true",
                        help="drop the new cluster's lt2 database even if it already holds tables")
    parser.add_argument("compose", nargs=argparse.REMAINDER,
                        help="after --: the docker compose arguments (--env-file, -f, -p) the stack uses")
    options = parser.parse_args()
    arguments = options.compose[1:] if options.compose[:1] == ["--"] else options.compose
    compose = Compose(arguments)

    config = compose.config()
    project = config["name"]
    image = config["services"]["postgres"]["image"]
    if image != f"postgres:{NEW_MAJOR}":
        fail(f"the compose file runs {image}, not postgres:{NEW_MAJOR}: run this from the new version's checkout")
    old_volume = f"{project}_{OLD_VOLUME}"
    if subprocess.run(["docker", "volume", "inspect", old_volume], stdout=subprocess.DEVNULL,
                      stderr=subprocess.DEVNULL, check=False).returncode != 0:
        log(f"there is no volume {old_volume}: nothing to copy")
        return

    stamp = dt.datetime.now(dt.timezone.utc).strftime("%Y%m%dT%H%M%SZ")
    os.umask(0o077)
    backup = options.backup_dir
    backup.mkdir(parents=True, exist_ok=True)
    roles_file = backup / f"{project}-pg17-roles-{stamp}.sql"
    dump_file = backup / f"{project}-pg17-{stamp}.dump"

    running = compose.running()
    clients = [s for s in DATABASE_CLIENTS if s in running]
    if clients:
        log(f"stopping {', '.join(clients)}")
        compose("stop", *clients)
    log("stopping postgres")
    compose("stop", "postgres")

    log(f"starting {OLD_IMAGE} on {old_volume} (no network)")
    run(["docker", "rm", "-f", TEMP_CONTAINER], check=False, stdout=subprocess.DEVNULL)
    run(["docker", "run", "-d", "--name", TEMP_CONTAINER, "--network", "none",
         "-v", f"{old_volume}:/var/lib/postgresql/data", OLD_IMAGE], stdout=subprocess.DEVNULL)
    try:
        wait_ready(TEMP_CONTAINER, "the PostgreSQL 17 copy")
        major = server_major(TEMP_CONTAINER)
        if major != 17:
            fail(f"{old_volume} holds PostgreSQL {major}, not 17")
        before = counts(TEMP_CONTAINER)
        total = sum(int(c) for c in before.values())
        log(f"{len(before)} tables, {total} rows")
        (backup / f"{project}-pg17-counts-{stamp}.txt").write_text(
            "".join(f"{t} {c}\n" for t, c in before.items()), encoding="utf-8")
        with open(roles_file, "wb") as out:
            run(["docker", "exec", TEMP_CONTAINER, "pg_dumpall", "-U", "postgres", "--globals-only"], stdout=out)
        with open(dump_file, "wb") as out:
            run(["docker", "exec", TEMP_CONTAINER, "pg_dump", "-U", "postgres", "-d", DATABASE,
                 "--format=custom", "--create"], stdout=out)
        if dump_file.stat().st_size == 0:
            fail("the dump is empty")
        log(f"roles written to {roles_file}, database to {dump_file} ({dump_file.stat().st_size // 1024} KB)")
    finally:
        run(["docker", "rm", "-f", TEMP_CONTAINER], check=False, stdout=subprocess.DEVNULL)

    log(f"starting postgres:{NEW_MAJOR} on {project}_postgresql")
    compose("up", "-d", "--no-deps", "postgres")
    new = compose.container("postgres")
    wait_ready(new, f"PostgreSQL {NEW_MAJOR}")
    if server_major(new) != NEW_MAJOR:
        fail(f"the compose postgres is not PostgreSQL {NEW_MAJOR}")
    tables = int(psql(new, TABLE_COUNT))
    if tables and not options.replace_new:
        fail(f"the new cluster's {DATABASE} already holds {tables} tables; nothing was changed in it. If they are "
             f"only a fresh migration (the stack was started before this script), run again with --replace-new. Stopped and not started again: " + (", ".join(clients) or "nothing"))

    log("restoring the roles")
    roles = globals_without_superuser(roles_file.read_text(encoding="utf-8"))
    subprocess.run(
        ["docker", "exec", "-i", new, "psql", "-U", "postgres", "-d", "postgres", "-X", "-q", "-v", "ON_ERROR_STOP=1"],
        input=roles.encode("utf-8"), check=True)

    log(f"replacing the new cluster's {DATABASE} with the copy")
    psql(new, f"DROP DATABASE {DATABASE} WITH (FORCE);", database="postgres")
    with open(dump_file, "rb") as source:
        run(["docker", "exec", "-i", new, "pg_restore", "-U", "postgres", "-d", "postgres", "--create",
             "--exit-on-error"], stdin=source)
    psql(new, "ANALYZE;")

    after = counts(new)
    if after != before:
        differ = sorted(set(before.items()) ^ set(after.items()))
        fail("the row counts differ: " + ", ".join(f"{t} {c}" for t, c in differ[:20]))
    log(f"the copy holds the same {len(after)} tables and {total} rows")

    if clients:
        log(f"starting {', '.join(clients)}")
        compose("up", "-d", "--no-build", "--no-deps", *clients)
    log(f"done; {old_volume} is kept as it was (remove it by hand once the new one has run for a while)")


if __name__ == "__main__":
    main()
