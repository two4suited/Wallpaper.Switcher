# Wallpaper.Switcher

A .NET tray app (Avalonia) that sets a new wallpaper of an interesting place every day.

## Workflow

Follow the `sheridan-workflow` skills from [Sheridan.Skills](https://github.com/two4suited/Sheridan.Skills), enabled in `.claude/settings.json`:

- `create-issue` to file work, `work-on-issue` to do it.
- `review-and-merge` for every pull request: Claude Opus reviews it, findings are fixed, and it is squash-merged without waiting for a person.
- `adr` for significant technical choices, in `docs/decisions/`.

Never commit to `main` directly.

## Comment on the issue as you go

- **Starting**: the problem as you understand it, the plan and the branch.
- **Findings**: anything that changes the picture, and why.
- **Pull request**: its link, what changed, how it was tested and what was not.
- **Review**: after each Opus round, what it found and what you did.
- **Stopping early**: where things stand and what is needed to go on.
- **Done**: what merged and anything left open.

## Layout

- `src/` app and library projects
- `tests/` test projects
- `docs/decisions/` ADRs

## Build and test

```bash
dotnet build
dotnet test
```

## Versioning

This is an app, so releases use calendar versioning tags (`vYYYY.MM.DD`).
