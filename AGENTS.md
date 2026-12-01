# Agent guidelines

Command Palette extension (.NET 11, Windows only) that shows GitHub repositories and pull requests and Azure DevOps pipelines.

## Layout

- `src/GitHubDevOpsLink` – the extension: pages, dock bands, `ServiceContainer` (DI and logging setup)
- `src/GitHubDevOpsLink.Services` – GitHub and Azure DevOps clients, SQLite cache, sync runners, config files
- `src/GitHubDevOpsLink.Console` – scratch harness for the services; not shipped

## Build

```
dotnet build src/GithubDevOpsLink.slnx -p:Platform=x64
```

- Platforms are `x64` and `ARM64`; always pass `-p:Platform`.
- If the build fails with `APPX3217` (Windows SDK not found), add
  `"-p:TargetPlatformSdkRootOverride=C:\Program Files (x86)\Windows Kits\10\\"`.
- Warnings are errors (`TreatWarningsAsErrors` in `Directory.Build.props`). Fix the cause; don't suppress a warning to get green.
  The only suppressions allowed are ones already in `GlobalSuppressions.cs` or `NoWarn` with a stated reason.
- Check Debug x64, Debug ARM64 and Release x64 after structural changes.

## Comments

Write a comment only when it explains something the code can't say: why it is done this way, a constraint, a workaround,
or behavior that would surprise a reader. Never write a comment that restates the next line.

Don't write:

```csharp
// Get current user
string user = await gitHub.GetCurrentUserAsync();

// Check if authenticated
if (!isAuthenticated) { ... }

// Add header
items.Add(header);
```

Do write:

```csharp
// The list endpoint doesn't compute mergeability; only fetching a single pull request does
var pr = await client.PullRequest.Get(owner, repository, number);
```

Rules:

- No step-by-step narration ("First...", "Then...", "Get...", "Check...", "Add...", "Create...").
- No XML doc comments that repeat the member name ("Gets the logs folder path." on `GetLogsFolderPath`).
  Use them only where a contract isn't obvious, such as return values, units or threading rules.
- Name things so the code reads on its own; rename before adding a comment.
- Delete or update a comment when you change the code it describes. Remove commented-out code.
- No section banners or "Added for X" notes. History belongs in git.

## Code conventions

- Dependencies go through the constructor. Don't add new `ServiceContainer.GetService<T>()` calls outside `ServiceContainer`
  and the existing page constructors.
- Don't block on async code (`.GetAwaiter().GetResult()`, `.Result`, `.Wait()`) in code that runs on the UI thread, such as
  command handlers. Start the work with `Task.Run` and report the result with a toast.
- Access tokens are encrypted on disk through `TokenProtector` and the `ConfigFileStore`. Never write them to logs or
  plain files, and don't add a new place that persists a token.
- Use `JsonNode` and `JsonArray` through their non-generic overloads and source-generated serializer contexts. The generic
  `JsonArray.Add<T>` and reflection-based serialization are not trim or AOT safe.
- Catch specific exceptions. A broad `catch (Exception)` is only for a boundary (a command handler or a background task)
  that logs and shows the user a message. Never use a bare `catch`.
- Don't duplicate logic between pages; put shared code in `PullRequestDisplay`, `PullRequestRefresh`, `SyncRefresh` or a new helper.
- Keep classes focused. Split a class that mixes unrelated concerns (for example persistence and API calls).
- Add `Directory.Packages.props` versions only for packages that are referenced. A package that looks unused may pin a
  transitive version (see the comment in `GitHubDevOpsLink.Services.csproj`); try a restore before removing one.

## Before finishing

- Build the solution with zero warnings.
- Don't commit unless asked, and never commit `*.user` files or anything under `bin/` and `obj/`.
