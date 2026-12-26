# ClearIsle · 清屿

[简体中文](README.md) · **English**

**Windows 10 / 11 x64 · Simplified Chinese interface · Offline · 0.5.0-dev · Development build**

[Download the Windows x64 pre-release](https://github.com/Reelinxy/ClearIsle/releases/tag/v0.5.0-dev)

ClearIsle now uses 0.x versions during development. This build is newer than the earlier v1.5.1 beta.

A shortcut on your D drive still opens an app that Windows no longer lists under Installed apps. ClearIsle follows the shortcut to the executable and shows the installation folder, registration details, and any matching uninstaller. You decide what to keep.

![Sample results for broken shortcuts. The inspector shows the missing target and what will be quarantined.](preview.png)

## What you can do

| Problem | How ClearIsle helps |
| --- | --- |
| An app is missing from the uninstall list | Deep Scan checks local fixed drives for executables and shortcuts. If ClearIsle finds a suitable uninstaller, you can confirm and run the original wizard. |
| Desktop or Start menu shortcuts no longer work | Filter for broken shortcuts and select eligible entries in bulk. ClearIsle checks the target again before quarantining the shortcut alone. |
| Files or registry entries remain after uninstalling | Review candidates against installation records, running processes, services, and startup entries. Files go into quarantine and registry entries are backed up before removal. |
| A browser opens an unfamiliar website | Inspect homepages, startup pages, extensions, policies, and shortcut URLs. On personally managed devices, review and back up eligible Chrome and Edge URL policies or shortcut changes before repair. |

## Snapshot timeline

This feature is in the development build. Open **系统快照** (Ctrl + Shift + S). Select **安装前记录** before installing an app. Wait for the baseline to be saved, then run the installer yourself. Select that baseline and choose **安装后对比** when installation finishes. You can also take manual snapshots and compare any two compatible records.

![An installation comparison using simulated data](history.png)

ClearIsle compares software registrations, startup entries, services, scheduled tasks, browser settings, shortcuts, and common program folders. Use the same PC, account, and privilege level. Unavailable locations appear separately. A difference cannot establish what caused it. Snapshots record selected metadata and cannot restore your system.

Snapshots and the ignore list are protected for the current Windows user in %LOCALAPPDATA%\ClearIsle\Records. Recording is manual. Up to 30 snapshots are retained, with no automatic deletion. The **重点关注** (Review) page lets you mute a specific app and restore its reminder without suppressing findings elsewhere.

The main inventory exports all groups except quarantine. Snapshot reports export the filtered view. Compact HTML omits the location column but can still reveal software names and domains. Detailed HTML and plain text can include full paths. Review unencrypted exports before sharing.

## After uninstalling

Choose **查看相关项** to review broken shortcuts, obsolete registrations, and known product folders. Unknown installation folders are read-only. During cleanup, a failed vendor check skips the affected items and records the reason. Use **最近一批备份** in quarantine to review the latest batch from this session.

## Related items

Select an identified app and choose **关联项目** (Related items). Review processes, services, startup entries, scheduled tasks, registry entries, shortcuts, and data folders. Exact executable matches and the original uninstall registration are marked as confirmed. Folder and name matches are clues. This read-only view uses the current scan and checks for common QQ and WeChat profile folders without reading chat content. Press Ctrl+C to copy the selected location.

## Getting started

1. Build this development version from source or download the [Windows x64 pre-release](https://github.com/Reelinxy/ClearIsle/releases/tag/v0.5.0-dev) and extract the archive. Start with the standard build in **普通权限版**. The initial scan selects nothing.
2. In **软件与卸载** (Apps and uninstall), search by name or path. Select a row to inspect it. Checkboxes determine which entries a batch action affects.
3. Uninstall unwanted apps first. You can continue browsing while the wizard runs. ClearIsle rechecks related entries when it exits.
4. Review backups in **隔离与恢复** (Quarantine and restore). Restart Windows and confirm everything works before permanently deleting backups.

**Uninstalling an app and permanently deleting backups cannot be undone through quarantine.** Quarantined files still use disk space. Restore requires the original computer and Windows account and never overwrites an existing item. See the [Chinese user guide](使用说明.txt) for backup locations.

## Build from source

Run the following commands in PowerShell from the repository root. The build uses the 64-bit .NET Framework 4.x C# compiler and WPF included with Windows. It requires no NuGet packages.

~~~powershell
.\build.ps1
.\test\verify-manifests.ps1
~~~

| Output | Permissions |
| --- | --- |
| outputs\普通权限版\清屿.exe | Runs with the permissions of the current process |
| outputs\清屿.exe | Requests administrator access for shared locations and machine-wide entries |

Both executables are portable and unsigned. Verify the source before running them. Elevating with a different account changes the profile and backup locations.

To build and verify a distribution, run the following command from a standard PowerShell session.

~~~powershell
.\package.ps1
~~~

The script creates a new subfolder under build, extracts the source archive, builds both executables from the extracted files, runs the tests, and checks the unpacked standard build in read-only mode. Look for PACKAGE OK before using the archives. It does not publish anything.

## Limitations and privacy

- Hidden entries, missing registrations, and vendor names are clues. Drivers, runtimes, and portable apps can also match. ClearIsle does not replace antivirus software.
- Protected folders, links, long paths, and other user profiles may limit coverage. Check **扫描提示** (Scan notes).
- Consult your administrator on managed devices. ClearIsle does not clear all browser policies.
- Scan results stay local. Redact account names, paths, and other private information before sharing reports or screenshots.

## Testing and feedback

The [tests](test/) cover core behavior, the interface, launch manifests, and read-only scanning on Windows 11 x64 with standard privileges. Uninstall tests use a simulated wizard. Real elevated cleanup and Windows 10 hardware still need verification.

When reporting a problem, include your Windows version, app version, privilege level, steps to reproduce, and expected behavior.
