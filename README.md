# Jellyfin Hardcover Plugin

A Jellyfin 12+ plugin providing **[Hardcover.app](https://hardcover.app)** metadata, cover art, external links, and per-user completion tracking for **Books** and **Audiobooks**.

## Features

### Metadata & Covers
- **Book & Audiobook Metadata Providers** (`Hardcover`): fetches title, description, authors/contributors, series & index, release date/year, genres, tags, community rating, and ISBNs.
- **Cover Image Provider**: fetches primary cover art (and edition covers) from Hardcover.
- **External IDs & Links**: stores the Hardcover book ID (`Hardcover`) and slug (`HardcoverSlug`) in `ProviderIds` and adds a direct link to `hardcover.app/books/<slug>` in Jellyfin.
- **Manual Identify**: supports Hardcover search inside Jellyfin's **Identify** dialog.
- **Client-side Rate Limiting**: paces GraphQL requests below Hardcover's 60 req/min limit with automatic `429` retry/backoff.

### Completion & Progress Tracking
- **Real-time tracking** via Jellyfin's `UserDataSaved` events:
  - Marks items **Currently Reading** (`status_id: 2`) when playback/reading starts and syncs audiobook progress periodically.
  - Marks items **Read** (`status_id: 3`) when finished (or at/above the configurable completion threshold, default `95%`, or manually marked Played) and optionally records the finish date.
- **Per-user tokens & settings**: each Jellyfin user can link their own Hardcover personal API token (designed around `IHardcoverAuthProvider` so OAuth device flow can be added cleanly later).
- **Scheduled Sync Task (`Sync Hardcover Completions`)**:
  - Pushes locally completed books/audiobooks to Hardcover.
  - Optional **two-way sync**: pulls books marked **Read** on Hardcover and marks matching items **Played** in Jellyfin (handy if you read ebooks in KOReader over OPDS with `hardcoverapp.koplugin`).

## Requirements

- **Jellyfin 12.0+** (`.NET 10`)
- A Hardcover personal API token from [hardcover.app/account/api](https://hardcover.app/account/api)

## Installation

### Via Jellyfin Plugin Repository (Recommended)

1. Open **Dashboard → Plugins → Manage Repositories → Add**.
2. Enter:
   - **Name:** `Hardcover`
   - **Repository URL:**
     ```text
     https://raw.githubusercontent.com/moenzuel/jellyfin-plugin-hardcover/main/manifest.json
     ```
3. Go to **Dashboard → Plugins → Catalog**, install **Hardcover**, and restart Jellyfin.

### Building from Source

```bash
dotnet build -c Release
dotnet test -c Release
dotnet publish Jellyfin.Plugin.Hardcover/Jellyfin.Plugin.Hardcover.csproj -c Release -o ./out
```

Copy `out/Jellyfin.Plugin.Hardcover.dll` into your Jellyfin server's plugin directory (e.g., `/config/plugins/Hardcover/`) and restart Jellyfin.

## Configuration

1. Open **Dashboard → Plugins → Hardcover**.
2. Optionally set a **Metadata API Token** (or leave blank to reuse the first configured user's token) and click **Test Metadata Token**.
3. Select each **Jellyfin User**, paste their Hardcover API token, toggle tracking options, and click **Save**.
4. In **Dashboard → Libraries → (your Books / Audiobooks library)**, enable **Hardcover** under metadata fetchers and image fetchers.

## License

Licensed under **GPL-3.0-only** (required for Jellyfin server plugin linking).
