# TwinSpace

让 Windows 上的两块屏幕独立切换桌面。把鼠标移到左屏，按 **Win + →** 切换工作区，右屏的视频会议或参考文档会留在原位。

[下载 Windows x64 版](https://github.com/ZhangsongLee/TwinSpace/releases/latest) · [使用说明](使用说明.md)

![TwinSpace 窗口总览，展示两块屏幕及六个演示窗口](总览示例.png)

## 开始使用

1. 在 Windows 11 x64 上下载 Release 中的 ZIP，解压到本地目录，双击 `TwinSpace.exe`。
2. 按 **Win + 空格** 打开总览，把窗口拖到上方的桌面。拖到另一块屏幕的桌面即可跨屏移动，拖到 **+** 可新建桌面。
3. 右键窗口设置应用规则。可固定到指定桌面、在每个桌面显示，或选择「无特定桌面」，让同一应用的不同窗口分别留在各自的桌面。

| 快捷键 | 操作 |
| --- | --- |
| Win + ← / → | 只切换鼠标所在屏幕，首尾不循环 |
| Win + 空格 | 打开或收起总览 |
| Ctrl + Win + ← / → | 使用 Windows 左右贴靠 |
| Ctrl + Alt + Shift + Backspace | 恢复所有受管窗口并退出 |

总览也可通过 **Esc**、点击面板外部或切换到其他应用收起。需要保留 Windows 原有的输入法切换或贴靠快捷键时，可在总览右上角的「设置」中关闭相应选项。

## 工作方式

TwinSpace 在当前 Windows 系统桌面中管理窗口的可见性。每块屏幕最多可建 8 个桌面。重启或更新程序后，仍然打开的窗口会恢复分组。重启电脑或关闭应用后，原窗口标识会失效，新窗口按应用规则分配。

设置和布局保存在 `%LOCALAPPDATA%\TwinSpace`。程序不联网。运行时通常有两个进程，其中一个负责在主程序异常退出后恢复窗口。若需要手动恢复，可运行压缩包内的 `恢复窗口并退出.cmd`。

## 从源码构建

在装有 .NET Framework 4.x 的 Windows x64 环境中，使用 PowerShell 进入仓库根目录运行以下命令。

```powershell
.\build.ps1
.\TwinSpace.exe
```

构建脚本使用系统自带的 C# 编译器。可另行构建测试程序，检查桌面边界和快捷键分发。

```powershell
.\build.ps1 -Tests -Output Checks.exe
.\Checks.exe --edges
.\Checks.exe --dispatch
```

双屏交互测试的运行条件和完整参数见[使用说明](使用说明.md#开发和测试)。
