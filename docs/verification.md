English | [Français](fr/verification.md)

# Verification

How to check a build of Sermofur yourself, what the automated tests cover, and the known limits of
version 0.2.

## Check it yourself

From the repository root, with the .NET 10 SDK (the CI runs the same steps on Windows, Linux and
macOS for every pull request):

```powershell
dotnet tool restore                 # CSharpier, pinned in .config/dotnet-tools.json
dotnet restore --locked-mode        # fails if a dependency differs from the lock files
dotnet build --no-restore           # expected: 0 warnings, 0 errors (warnings are errors)
dotnet test --no-restore            # expected: every test passes
dotnet csharpier check .            # expected: no formatting difference
```

Package and install the tool locally, then run it:

```powershell
dotnet pack src/Sermofur.Cli -c Release -o artifacts/packages --no-restore
dotnet tool install Sermofur --version 0.0.0-dev --tool-path artifacts/tools --configfile nuget.local.config --no-cache
./artifacts/tools/smf --help      # expected: exit 0, first line "Sermofur 0.0.0-dev"
```

Try it on a disposable instance, never on a folder that holds real memory:

```powershell
mkdir $env:TEMP/sermofur-check; cd $env:TEMP/sermofur-check
<path-to>/smf init --json         # "created": true
<path-to>/smf claim add "sample claim" --origin user --json
<path-to>/smf doctor              # Overall: healthy_with_warnings, exit 0
```

`healthy_with_warnings` is the expected state of a sound instance: the capabilities that are not
delivered yet (laya, model) are reported as warnings, and so are the daemon when it does not run
and the MCP server when the instance root does not declare it.
`artifacts/` and `TestResults/` are ignored by Git.

## What the tests cover

- Domain: scope tree, kind hierarchy, visibility of ancestors only (generated trees included),
  cycles and invalid parents.
- Storage: schema initialization, foreign keys (application check), persistence and history
  across connections, idempotency (same key, changed content, concurrent replays), future schema
  and corrupt database refused, projection lost or impossible after commit then rebuilt by
  export.
- Isolation: client A / client B, separate instances, forged visibility refused by the service,
  evidence bound to the scope of its claim, cross-client errors without content.
- Scopes: nested clients in both directions, a project in another client's tree (including through
  `..`), overlapping sibling projects, taken ID with the same message whoever owns it, identical
  mapping, invalid slugs and kinds, parent outside the context, NUL and overlong mappings, a
  concurrent `scope add` simulated just before the transaction, a deleted mapped folder, mappings
  stored with forward slashes, backslash mappings in the store still read, and a forward-slash mapping
  refused as a duplicate of the same stored backslash mapping.
- Discovery (fail-closed, ADR 0010): nearest instance, nested `init` refused, a foreign
  `.sermofur` entry in the target directory or in a parent stopping discovery and `init` and left
  untouched, a damaged child instance stopping discovery (no `instance.json`, only `memory.db`,
  only `records/`) and, through the CLI, `init`, `root`, `status`, `export`, `scope list` and
  `claim add` with nothing written in the ancestor instance, an unreadable `.sermofur` entry
  (deny ACE, Windows only) stopping discovery, a `.sermofur` link refused, dangling or not (a
  junction on Windows), including by `doctor`.
- doctor on an invalid entry: `invalid_instance: foreign`, `invalid_instance: damaged` and
  `invalid_instance: unreadable` in the `instance` check, exit 5, nothing written in the ancestor
  instance; for foreign and damaged entries, also nothing written in the entry nor in the start
  folder when doctor starts from a subfolder of the folder that holds the entry.
- CLI: real processes and in-process runs, JSON output and exit codes, mandatory `--origin`,
  `--help` anywhere, `--` separator, command-line bounds (128 arguments, 16,384 characters, NUL),
  bounded random input on the `claim show` identifier (fixed seed), UTF-8 stdout with non-ASCII
  text and stderr without BOM (ASCII messages) in a real process, accents kept literal while
  backticks and HTML stay escaped.
- doctor: read-only behavior, `scope_overlap`, `scope_mappings`, identity mismatch, `search_index`
  out of sync, FTS5 available.
- Migration (ADR 0012): a format 1 instance built by the published 0.1.1 tool (test fixture) keeps
  every record, history row, idempotency key, scope and projection; claims and RETEX get indexed;
  the backup is a consistent format 1 database; other commands refuse format 1 without writing;
  an interruption after the backup, inside the transaction or before `instance.json` leaves a
  usable instance that `migrate` completes; `migrate` is idempotent.
- Sources: hash of exactly the bytes read, BOM accepted, empty, binary, Latin-1, oversized,
  missing and folder refused with stable codes; a file of a narrower scope, of another client,
  outside the instance or in `.sermofur` refused; idempotent add; reindex reporting unchanged,
  modified (previous hash in history), missing and restored, with the index following; reindex
  reading only the declared sources of the current scope; evidence freezing the source hash;
  index rebuild after a desynchronized index, reading every source again with history under the
  system actor, dropping a lost source and rolling back entirely when a read fails, counting
  visible objects only; a source of an ancestor moved to a scope created on its folder; a scope
  created during a source add seen under the write lock; one file is one source whatever the case
  typed, the file system deciding (case and NFC/NFD); a scope mapping typed in another case
  stored as named on disk, doctor warning on a stored variant; `.sermofur` unreachable through a
  case variant; doctor reporting a misplaced index entry and a source left in a broader scope; a
  file reached through a link refused; a FIFO refused without blocking (Linux and macOS).
- Recall (ADR 0013): at most 3 explained results in a stable order; content added to a sibling
  scope changes neither presence, order nor score of visible results; invalidated claims never
  first, counted as excluded; best passage and freshness of sources; query syntax treated as text;
  limit bounds; a real process on a read-only store writing nothing. The query tokens equal the
  index tokens (accents, CJK, emoji, separators).
- Challenge: independent contradiction capping confidence at medium, LLM contradiction noted
  without refuting, format 1 evidence read as support, source changed then gone, invalidated and
  review due, at most 3 close claims never called contradictions with nothing written, a claim of
  another client answering like an unknown one.
- Owner (ADR 0014): an entry of another account refused at discovery and named by doctor, own
  entries recognized, `instance.json` over 64 KiB damaged; on Linux and macOS a real entry owned by
  root through passwordless sudo, owner and group changed separately (fails if sudo is not
  available); on an elevated Windows session, an entry owned by SYSTEM refused and one owned by
  Administrators accepted.
- Properties (FsCheck): mapping normalization stays inside the root, is stable and portable
  across separators; the command-line grammar keeps every argument after `--` positional and never
  takes an option value starting with `--`.
- Daemon (ADR 0015, 0016): frames at and beyond 256 KiB, truncated, empty, malformed JSON and
  invalid UTF-8, arbitrary bytes (FsCheck), argument vectors that survive a round trip; hello,
  version mismatch, second daemon, a `run` whose folder differs from that of its `hello`; registry
  (idempotence, the same refusals as a direct command, unreadable or oversized registry left untouched,
  moved instance), serving gate (nothing read outside the registry, nested instance not served,
  idle and unregistered instances closed); a real `smf daemon run` process; the socket folder of
  another account (sudo) or open to others refused on Linux and macOS; thirteen real commands
  compared byte for byte with and without the daemon; writes through the daemon seen directly;
  `doctor` and `status` reporting it; timeouts, departures during queued and running writes,
  `--key` replays; service definitions (systemd, launchd, task XML and quoting); the service
  commands with a simulated manager; the supervisor bringing a killed daemon back; and, in CI only,
  the real service of each system installed, killed, piloted and removed (`RealServiceTests`).
- Session ends (`DaemonSessionTests`): a shutdown during a write answers it, a write waiting for
  the lock gets `daemon_stopping` and never runs; an accented output of about 600 KiB answered once and a
  16 MiB one refused with `response_too_large`, the session going on; `daemon`, `mcp`, `init`,
  `doctor` and help refused by the daemon (`cli_only`); another version reported before the
  protocol, with the remedy of the side that is behind; a daemon closing after a `run`: the write
  is not replayed directly (`daemon_interrupted`, nothing stored), the read runs directly; a
  refused hello never followed by a direct run; an answer to another request refused; an MCP call
  cancelled during a slow command, the next calls getting their own answers.
- Service hardening (`ServiceHardeningTests`): system tools resolved by absolute path, never from
  a relative folder; `$` escaped and line breaks refused in a systemd unit; removal of what was
  never installed; a different `PATH` not reinstalling; `smf daemon stop` waiting for the lock of
  a draining daemon before calling the service manager; a refused definition (Windows task,
  systemd unit) stopping nothing; the Windows task refusing
  `SERMOFUR_DAEMON_HOME`; the supervised daemon getting the recorded environment; atomic writes
  keeping the permissions of a file (Linux and macOS) and leaving no temporary file.
- Stop path (`ServiceTests`, `ServiceHardeningTests`, `DaemonSessionTests`): the wait announced on
  stderr while the JSON stays intact; a daemon that starts listening during the wait asked to stop;
  a failed upgrade starting the previous, older daemon again without a false warning, and leaving a stopped service stopped; the second signal not cancelled (unit test of the handler); on
  Windows, a client refused in well under its connect timeout during the drain; stoppers waiting
  longer than the drain, with the same value in the systemd unit and the launchd plist; the
  previous scheduled task rebuilt from its definition (accented paths included) when the new one
  does not start, and the new one removed when nothing can be put back; a missing `schtasks.exe` reported as an unavailable service manager; launchd given time to
  remove the agent, and a bootstrap in error 5 tried again.
- Load (`DaemonLoadTests`, `SharedFilesTests`, `ServiceTests`): a write behind a long write
  refused with `daemon_busy` at the deadline and never run; a read waiting for a place refused
  after its own limit, long before the deadline; a place that comes too late given back without
  starting, the next write starting at once; no place at all refused as a limit; with
  every place taken, a hello and a status answered while an extra read waits, then runs; a write
  that leaves while it waits for a place gives the turn of its instance back; a read waiting for
  a place refused with `daemon_stopping` on shutdown; facing `daemon_stopping` or `daemon_busy`,
  the CLI runs a read directly and never sends a write again; a daemon that welcomes and never
  answers: the CLI runs a read directly and reports a write `daemon_interrupted` without storing
  it, `smf daemon status` reports it running and not answering, and `smf daemon install`
  replaces it; 24 recalls and a write on a
  real instance all answered; eight concurrent registrations all kept; a registry held by another
  process reported `registry_busy`, and one held open by a reader replaced once the reader lets
  go; two rewrites of the registry with the same date and size both seen by the daemon, a
  registry dated in the future read by its stamp only; four writers of one journal keeping all
  their lines across two rotations; a journal whose turn another process holds never holding the
  caller; lock files and new folders private on Linux and macOS, and a lock file left open to
  others by an older version narrowed.
- The whole test run uses its own `SERMOFUR_DAEMON_HOME`: it never reaches the daemon of the
  developer.
- MCP bridge (ADR 0017): the real protocol with the client of the official SDK against a
  `smf mcp serve` process (initialization, eight tools with closed schemas, a write then a recall
  identical to `smf recall`); read tools identical to the CLI; claims of a sibling scope unknown to
  challenge, evidence and feedback and absent from recall; path and scope fields refused; writes
  recorded as `llm` with the host as actor, idempotent replays, `--` texts kept, option values
  starting with `--` refused, `preferences` and `decisions` not offered; feedback as a draft RETEX
  that changes neither rank nor confidence; no daemon (error in under a second, server still up),
  instance not registered, outside any instance, daemon of another version, daemon restarted under
  the same bridge, ten parallel calls; `.mcp.json` edited with every other entry kept byte for byte
  (FsCheck: install then remove gives back the same bytes), invalid files left untouched, the
  `mcp` check of doctor.
- Codex declaration: the `[mcp_servers.sermofur]` table added, its `command` and `args` lines
  updated while keys and sub-tables added by the user stay, the table removed with its
  sub-tables, every other line kept byte for byte, comments, profiles, array tables, multi-line
  strings holding a header-like line and array values left alone, CRLF files kept CRLF, Windows
  paths written as TOML literal strings; refusals (inline or dotted key, unclosed multi-line
  string, table twice); comments above the next table kept on removal; FsCheck: install then
  remove gives back the same text (comments, sub-tables, CRLF), plus a final line break when the
  file had none, the one documented exception; removal from the middle keeps the rest; `--host`,
  `--scope`, the user configuration under `CODEX_HOME`, doctor per host. The test run uses its own
  `CODEX_HOME`.
- Configuration writes (ADR 0016): a link in place of `instances.json` or `service.json` refused
  with `unsafe_path` and the target left as it was, through `AtomicFile` and through each of the two
  writers themselves (the registry and the recorded service); a `.mcp.json` or `config.toml` that is
  a link, through one link and through two, written in its final target with the link still a link,
  and `smf mcp install` naming the file it replaced, including through a link whose target is
  written relative to its own folder; a followed chain refused when it leads nowhere,
  to a folder straight away or after a step, in a circle, or past ten links, where ten are still
  followed; a folder never written as a file; on Linux and macOS the final target keeping its own
  permissions exactly, neither widened nor narrowed. A symbolic link to a file needs an elevated
  session or developer mode on Windows, so these facts are reported as skipped without one.
- Supervised environment: a `service.json` holding a variable nobody carries, a path variable that
  is not absolute and a `PATH` of mixed entries gives the daemon the carried variables only, with
  the absolute entries of `PATH` only, one journal line per variable left out whole and one for a
  `PATH` kept with fewer entries; an empty entry of `PATH` left out and reported like a relative
  one; an absolute entry of `PATH` between quotes carried as written on Windows and left out elsewhere,
  a single path between quotes always left out; the
  name of a variable left out cut at 64 characters; an `install` that installs nothing writing no
  line about what the service carries. A `service.json` that is truncated, holds null fields, holds a
  null argument, or does not run `daemon run` side by side and in that order reads as nothing
  installed; one without an environment reads as one with no variable.

## Daemon measures

`TenWritersNeverMeetStorageBusy` (`--filter Category=DaemonLoad`, one minute with
`SERMOFUR_PERFORMANCE=1`): on 2026-10-08, Windows 11, Intel Core i7-1255U, ten clients wrote 430
claims in ten seconds, none lost or doubled, no `storage_busy`; the daemon added **2.9 ms** at the
95th percentile to a command on an open instance (limit of the spec: 50 ms). With no daemon, the
CLI pays one file-system lookup before running directly (under 100 ms, `NoDaemonMeansNoClient`).

`TwentyFourRecallsAndAWriteAllAnswerAndHellosStayInTime`: on 2026-10-09, same machine (12
logical processors, so 11 places), 24 recalls and a write sent at once on an instance of 40 claims
all answered in 0.6 to 1 s run alone; the slowest hello took 30 to 45 ms (about 220 ms on a
first, cold run), against the 500 ms after which the CLI runs directly. Within the full suite,
with other tests loading the machine, a hello took up to 1.8 s once: with every core busy, the
CLI then simply runs the command directly. The test allows 5 s, so that a loaded CI runner does
not fail it, and reports the values it saw.

## Recall performance

Reference measure of the spec (SC-004), `RecallPerformanceTests`, run with
`SERMOFUR_PERFORMANCE=1 dotnet test -c Release --filter Category=Performance`: 10,000 claims and
RETEX (half of the claims with evidence, some of it contradicting) plus 1,000 sources of about
20 KiB (11,000 objects, 20,000 indexed passages), 30 questions of three frequent terms, each on a
newly opened read-only store, as a CLI command does. On 2026-10-08, Windows 11, Intel Core
i7-1255U, 32 GB: **p50 346 ms, p95 414 ms, max 443 ms**, under the 1 s ceiling of the spec. The
300 ms p95 target set by the 0.1 plan is not reached: most of the time goes to reading the term
frequencies of the vocabulary table and the visible passages.

## Known limits

- Platforms: the CI builds and runs the tests on Windows, Linux and macOS for every pull request
  and push to `main`; manual checks (console code page, network drive) were done on Windows.
- Console code page: switching to UTF-8 and restoring the original code page are not tested
  automatically, because tests redirect both streams and that branch then does not run. Restoring
  on normal exit and on a handled error was checked by hand on Windows (cmd.exe, `chcp` before and
  after). Restoring on Ctrl+C was not checked.
- Discovery: a `.sermofur` entry counts as an instance only if it is a directory holding
  `instance.json`; any other entry blocks Sermofur below it. The unreadable case is tested on
  Windows only. Mappings are compared lexically (no canonicalization of case, 8.3 aliases or
  Unicode normalization). The owner check is verified on Windows, Linux x64 and macOS arm64;
  macOS x64 is not.
- On Unix, the publishing rename of `init` does not detect an empty `.sermofur` created in the
  instant before it; this race is not tested.
- A mapped network drive is refused by the code but this was not tested, for lack of such a
  drive.
- Not delivered, hence not verified: Laya inference, UI, self-contained
  installer, consolidation, semantic similarity. No power loss was simulated.
- Recall performance (SC-004) is a reference measure, not a guarantee: see [Recall performance](#recall-performance). It runs only
  with `SERMOFUR_PERFORMANCE=1` and is not part of the CI.
- The tool package requires the .NET 10 runtime.
