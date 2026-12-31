# Downloads

To install BuildFinch itself, see [Installation](Installation.md). The **Downloads** screen inside the app manages artifacts from Expo.

1. In [Builds](Expo-Build-Manager.md), choose a finished build with an available file and select **Download**.
2. Choose where to save the file. Use **Choose folder** to change where future save dialogs start.
3. Open **Downloads** to see the queue. The default is two simultaneous downloads. Set **Parallel downloads** from one to four.

![Downloads showing three saved files and a matching SHA-256 checksum for build 84](images/Downloads.png)

## Automatic downloads

After choosing a default folder, open **Downloads → Automation** to opt in for this project. Pick a platform and environment and save. Completed packages use the same download queue and checksum checks as manual saves. Existing files are skipped. If you change the folder, save the rule again. Retention lets you review older automatic files and confirm removal individually.

## Recover or check a transfer

Press **Ctrl+F** (**Command+F** on macOS) to search history by filename, platform, version, build ID or profile. Combine the search with **Completed**, **Failed** or **Canceled**. Choose **Reset** before clearing the full project history.

Use **Copy SHA-256** to copy the original recorded checksum. Choose **Verify** to check the file as it exists now.

Pause keeps the connection and its queue slot. If it times out, use **Retry** with the original project selected. Quitting the app cancels unfinished transfers. They do not resume across restarts.

**Saved locally** means a previously downloaded file still exists. Select **Verify** in History to compare its contents with the checksum recorded at download time. If the check fails, download a fresh copy before using it.

**Retry failed** retries matching builds from this project whose latest attempt failed. Select a destination folder once. BuildFinch skips active builds and existing filenames. Each transfer starts from the beginning. Progress shows the transfer rate and, when a total size is available, estimated time remaining.

For a missing or moved download, choose **Locate file** and pick the original file. BuildFinch updates the saved path only when the file matches the recorded SHA-256.

**Clear history** removes the records and checksums. Files stay in the destination folder.
