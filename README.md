# CSharpForge Duplicate Photo Finder

Duplicate Photo Finder is an Avalonia desktop app for finding duplicate images in a selected folder and safely moving selected duplicates to the operating system trash or recycle bin when available.

## Projects

- `src/DupePhotos.Core`: testable duplicate detection engine.
- `src/DupePhotos.App`: cross-platform Avalonia desktop app.
- `tests/DupePhotos.App.Tests`: app ViewModel and file-removal service tests.
- `tests/DupePhotos.Core.Tests`: unit tests for scanning and duplicate detection.

## Using Duplicate Photo Finder

1. Drop a folder on the window, or press **Choose folder…** (Ctrl+O). Untick **Include subfolders** to scan only that folder.
2. Each group shows its copies side by side. Green cards are kept, red cards are ticked for removal. The highest resolution, biggest file and oldest copy are marked.
3. Use **Keep this one** on a card, or **Auto select duplicates** to keep the suggested copy in every group. Groups that only might match ("Review") are never auto selected.
4. Click a photo to see it larger, then **Move to Recycle Bin** (Delete). Duplicate Photo Finder won't remove every copy of a photo, and you confirm before anything is moved.

Keyboard: Ctrl+O choose folder, F5 rescan, Delete move ticked files to the Recycle Bin, Esc close the preview or cancel a scan.

## Duplicate Detection

The scanner uses a staged local-only pipeline:

1. Group by file size for cheap exact-match candidates.
2. SHA-256 file hash for byte-identical duplicates.
3. Normalized decoded-pixel hash for same image data with different file bytes.
4. Perceptual dHash for resized or recompressed visual duplicates.
5. Grayscale verification for perceptual matches to reduce false positives.

## Releases

Releases make themselves. Every push to `main` that changes the app (not just documents or
workflows) is built and tested, gets the next version number (`1.0.0` becomes `1.0.1`) and is published on
the [Releases](../../releases) page for Windows, Linux and macOS (x64
and arm64) by `.github/workflows/release.yml`. If something fails,
nothing is released. For a bigger step (`1.1.0` or `2.0.0`), run the Release workflow by hand from
the Actions tab and pick `minor` or `major`.

## Microsoft Store

`.github/workflows/store.yml` packages the app as an MSIX and sends it to the Microsoft Store
with Microsoft's [Store Developer CLI](https://learn.microsoft.com/windows/apps/publish/msstore-dev-cli/github-actions).
Every new release is packaged (`1.2.3` as `1.2.3.0`) and sent for certification.
You can also run it by hand from the Actions tab, which by default leaves the submission as a
draft in Partner Center. It does nothing until `STORE_IDENTITY_NAME` is set, and with the identity
variables set but no `STORE_PRODUCT_ID` it only builds the package and keeps it on the run's page.

The package isn't signed here: the Store signs MSIX packages itself.

### One-time setup

1. **Let GitHub reach Partner Center.** In Partner Center, under Account settings > User
   management > Microsoft Entra applications, add (or create) an Entra app and give it the
   **Manager** role. In the Entra admin center, create a client secret for that app.
2. **Add these secrets** (Settings > Secrets and variables > Actions > Secrets; organization
   secrets work too, so all your apps can share them):
   - `AZURE_AD_TENANT_ID`: the Entra tenant ID
   - `AZURE_AD_APPLICATION_CLIENT_ID`: the app's Application (client) ID
   - `AZURE_AD_APPLICATION_SECRET`: the client secret
   - `SELLER_ID`: your Seller ID from Partner Center (Account settings > Legal info > Developer)
3. **Add these variables** (same page, Variables tab). The identity values are in Partner Center
   under your app > Product management > Product identity, and must match exactly:
   - `STORE_PRODUCT_ID`: the Store ID (12 characters, starts with `9`)
   - `STORE_IDENTITY_NAME`: Package/Identity/Name
   - `STORE_PUBLISHER`: Package/Identity/Publisher (starts with `CN=`)
   - `STORE_PUBLISHER_DISPLAY_NAME`: Package/Properties/PublisherDisplayName
   - `STORE_DISPLAY_NAME`: the app name you reserved in Partner Center
   - `STORE_ARCH` (optional): `x64` by default. More than one, separated by commas, makes a bundle
4. **Turn on GitHub Actions** for this repository if it's off.

Microsoft only lets an app be updated this way once it's live in the Store. For a brand-new app,
reserve the name in Partner Center, set the identity variables (everything except
`STORE_PRODUCT_ID`), run the workflow by hand, and upload the `.msix` from the run's page in your
first Partner Center submission. After that one is live, add `STORE_PRODUCT_ID`.

### Releasing

- The version must be higher than the one live in the Store, and the Store only accepts a last
  part of `0` (the workflow makes `v1.2.3` into `1.2.3.0`).
- The Store's automated publishing works for free apps only.
- Store listing text and screenshots stay as they are in Partner Center; only the package changes.

## Local Verification

```bash
dotnet test
```

Run the Avalonia app locally:

```bash
dotnet run --project src/DupePhotos.App/DupePhotos.App.csproj
```

## Publish For Windows From Linux

Create a self-contained Windows x64 build:

```bash
dotnet publish src/DupePhotos.App/DupePhotos.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts/publish/win-x64
```

The Windows executable is written to:

```text
artifacts/publish/win-x64/DupePhotos.App.exe
```

To omit debug symbol files from the publish folder:

```bash
dotnet publish src/DupePhotos.App/DupePhotos.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o artifacts/publish/win-x64
```

## Privacy

The app works entirely on your PC and sends nothing over the internet. See the [privacy policy](PRIVACY.md).

## License

[MIT](LICENSE). Free and open source.
