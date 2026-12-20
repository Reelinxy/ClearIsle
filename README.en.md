# ClearIsle · 清屿

[简体中文](README.md) · **English**

**Windows 10 / 11 x64 · Simplified Chinese interface · Offline · v1.5.1 beta**

A shortcut on your D drive still opens an app that Windows no longer lists under Installed apps. ClearIsle follows the shortcut to the executable and shows the installation folder, registration details, and any matching uninstaller. You decide what to keep.

![Sample results for broken shortcuts. The inspector shows the missing target and what will be quarantined.](preview.png)

## What you can do

| Problem | How ClearIsle helps |
| --- | --- |
| An app is missing from the uninstall list | Deep Scan checks local fixed drives for executables and shortcuts. If ClearIsle finds a suitable uninstaller, you can confirm and run the original wizard. |
| Desktop or Start menu shortcuts no longer work | Filter for broken shortcuts and select eligible entries in bulk. ClearIsle checks the target again before quarantining the shortcut alone. |
| Files or registry entries remain after uninstalling | Review candidates against installation records, running processes, services, and startup entries. Files go into quarantine and registry entries are backed up before removal. |
| A browser opens an unfamiliar website | Inspect homepages, startup pages, extensions, policies, and shortcut URLs. This beta supports backing up and removing individual policy values for a limited set of known portal sites. |

## Getting started

1. Download the Windows x64 beta from [Releases](https://github.com/Reelinxy/ClearIsle/releases) and extract the archive. Start with the standard build in **普通权限版**. The initial scan selects nothing.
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
| outputs\普通权限版\清理助手.exe | Runs with the permissions of the current process |
| outputs\清理助手.exe | Requests administrator access for shared locations and machine-wide entries |

Both executables are portable and unsigned. Verify the source before running them. Elevating with a different account changes the profile and backup locations.

## Limitations and privacy

- Hidden entries, missing registrations, and vendor names are clues. Drivers, runtimes, and portable apps can also match. ClearIsle does not replace antivirus software.
- Protected folders, links, long paths, and other user profiles may limit coverage. Check **扫描提示** (Scan notes).
- Consult your administrator on managed devices. ClearIsle does not clear all browser policies.
- Scan results stay local. Redact account names, paths, and other private information before sharing reports or screenshots.

## Testing and feedback

The [tests](test/) cover core behavior, the interface, launch manifests, and read-only scanning on Windows 11 x64 with standard privileges. Uninstall tests use a simulated wizard. Real elevated cleanup and Windows 10 hardware still need verification.

When reporting a problem, include your Windows version, app version, privilege level, steps to reproduce, and expected behavior.
