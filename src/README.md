# 源码导读

入口在 `Window.cs`。项目使用 C# 和 WPF，运行时从程序资源加载 `Main.xaml` 和 `History.xaml`。修改界面后请在仓库根目录重新运行 `.\build.ps1`。

| 想了解的问题 | 从这些文件开始 |
| --- | --- |
| 独立构建与压缩包校验 | ../package.ps1、../test/ReleaseCheck.cs、../test/TestPaths.cs |
| 快照的采集范围与跳过策略 | SnapshotCapture.cs、SnapshotLocations.cs |
| 快照身份与差异分类 | Snapshots.cs |
| 本地加密存储、并发检查与偏好 | LocalRecords.cs、FocusRules.cs |
| 时间线、安装配对和操作入口 | HistoryWindow.cs、History.xaml |
| 离线 HTML 与 TXT | Reports.cs |
| 记录和对比的回归测试 | ../test/HistoryChecks.cs、../test/HistoryUiChecks.cs |
| 如何从快捷方式找到软件 | `Shortcut.cs`、`Discovery.cs`、`Scan.cs` |
| 什么情况下允许直接启动卸载器 | `Uninstall.cs`、`AppActions.cs` |
| 如何判断目录是否可以隔离 | `Files.cs`、`Folders.cs` |
| 如何限制注册表清理范围、检查导航网址 | `Registry.cs`、`Browser.cs` |
| 如何备份、恢复并局部刷新列表 | `Vault.cs`、`Updates.cs` |
| 侧栏、详情、通知和勾选状态如何联动 | `Window.cs`、`Inspector.cs`、`Status.cs`、`Style.cs` |

改动可处理范围时，请同时添加应当跳过的反例，尤其是文件已被替换、默认关联仍在使用、其他账户仍需使用的情况。
