# Contributing

Use the .NET 10 SDK and open `KaraokeToolkit.slnx` in your editor. Windows is
the primary development and desktop test platform. Build and test from the
repository root:

```powershell
dotnet build KaraokeToolkit.slnx
dotnet test KaraokeToolkit.Tests/KaraokeToolkit.Tests.csproj -c Release
```

## Branch workflow

Use `master` as the stable integration branch. Discuss substantial changes
before starting. See the [development index](README.md) for project guidance.

1. Start from an up-to-date `master`. Create a short-lived branch for each
   change, such as `feature/shared-controls` or `fix/settings-layout`.
2. Keep related work on that branch. Follow the
   [commit conventions](development/commit-conventions.md), run the relevant
   checks and push the branch. Open a pull request against `master` describing
   the change and verification results.
3. Once reviewed and tested, merge into `master`. Confirm the merged change
   is in `origin/master` and check both copies of the branch for later work.
4. Switch back to `master` and update it with `git pull --ff-only`. Delete
   the merged local branch with `git branch -d feature/shared-controls` and
   the remote branch with `git push origin --delete feature/shared-controls`
   if GitHub hasn't already removed it. Substitute your branch name. If Git
   refuses deletion, check for unmerged commits before taking further action.

## Release preparation

Keep the current version through feature work, fixes and merges. When the
maintainer is ready to release, prepare the version bump and changelog together
in a separate change. Follow the [versioning guide](distribution/versioning.md)
to tag the exact release commit on `master`.

The maintainer sets release priorities and makes final decisions on changes
and releases. Contributors can propose changes through issues and pull requests
where they have repository access.
