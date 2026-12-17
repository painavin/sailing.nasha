# Public files: adding photos and documents to the site

> Feature: [Public files](../features.md#public-files). Design: [public-files.md](../architecture/site/public-files.md), [site side](../architecture/site/public-files-site.md).
> Last updated: 2026-12-16.

The site container `site` (in the storage account `svnashastorage`) holds photos and documents for pages. You change it in Storage Explorer or with `az`, signed in as Navin; there is no admin screen. A page asks the server for the list of files in a folder and shows them, so **adding a photo is uploading a file**: no file name is looked up.

## 1. Everything in `site` is public

The read token covers the whole container, so **any file in it can be read by anyone who loads a page that asks for it**. Put only files meant for the public there: no crew documents, no passports, no private photos. Delete a file you uploaded by mistake at once (it disappears from pages within about 5 minutes, the listing cache).

## 2. Folders and names

| Folder | Used by | What to put there |
|---|---|---|
| `our-story/` | the carousel on [Our story](../architecture/site/public-files-site.md#3-the-carousel) | any number of `.jpg`, `.jpeg`, `.png` or `.webp` photos |
| `docs/` | reserved for the site's documentation links | `.pdf` files |

- Folder names are lower case letters, digits, hyphens and slashes, at most 64 characters.
- **File names are free.** Pages show every photo in the folder, **sorted by name**. To choose the order, start the names with numbers: `01-sunrise.jpg`, `02-at-the-helm.jpg`. Spaces and capitals work but dashes are tidier.
- A photo's description for screen readers comes from its name: the extension and a number prefix are dropped and dashes become spaces, so `02-at-the-helm.jpg` is described as "at the helm". Name photos for what they show.
- Other file types in a folder are ignored by the page.

## 3. Adding, replacing and deleting

**Storage Explorer:** open `svnashastorage`, then Blob Containers, then `site`; make or open the folder; Upload. Replacing is uploading a file with the same name; deleting is Delete. A page notices a change within about 5 minutes.

**Azure CLI** (signed in with `az login`; `--auth-mode login` uses your Entra role, never an account key):

```sh
az storage blob upload --account-name svnashastorage --container-name site --auth-mode login \
  --name our-story/02-at-the-helm.jpg --file ./02-at-the-helm.jpg --overwrite

az storage blob delete --account-name svnashastorage --container-name site --auth-mode login \
  --name our-story/02-at-the-helm.jpg

az storage blob list --account-name svnashastorage --container-name site --auth-mode login \
  --prefix our-story/ --query "[].name" -o tsv
```

## 4. Web-size photos, with the location removed

A page loads every photo in the folder, so keep each to roughly 1600 pixels on the long side and a few hundred kilobytes. Phone photos carry the **GPS position**, the camera and the time. The server cannot strip them (the files never pass through it), so you do it before upload.

**One command that works on any Mac** (`sips` is part of macOS; `exiftool` is not installed by default):

```sh
sips -s format bmp in.jpg --out /tmp/in.bmp && sips -s format jpeg -s formatOptions 80 /tmp/in.bmp --out out.jpg
```

A BMP holds pixels only, so converting through it drops everything else, and the second step writes a fresh JPEG. Add `-Z 1600` to the second `sips` to shrink a photo whose long side is over 1600 pixels; **do not add it to a smaller photo, because `-Z` enlarges it**.

**What I checked** (2026-12-16, macOS with `sips`, a 1028 pixel JPEG with a hand-made GPS block of latitude, longitude and their N/W references):

- **`sips -s format jpeg in.jpg --out out.jpg` does NOT remove the location.** The GPS block was still in `out.jpg`. The same holds going through PNG or TIFF, and `sips -d GPS`, `-d exif` do nothing. Do not use them.
- **Through BMP, the GPS block was gone** in `out.jpg` (the file kept only a small block with the picture's size and colour space), and the picture stayed 4:3 sRGB.
- `-Z 1600` on a 1028 pixel photo made it 1600 pixels wide (it enlarges).

**What I could not check:** a phone photo taken in portrait (the rotation is a metadata tag, and the BMP step may or may not apply it: open `out.jpg` and look before uploading), HEIC input, and files with an embedded colour profile other than sRGB. Check one real photo of yours the first time: `sips -g all out.jpg` shows its size and profile, and opening it in Preview (Tools, Show Inspector, the GPS tab) must show no location.
