<div align="center">
  <img src="assets/icons/DeskPins.svg" alt="DeskPins" width="96" height="96">
  <h1>DeskPins · 桌钉</h1>
  <p>轻量、免安装的 Windows 桌面便签<br>复刻 Stickies 的熟悉工作流，并为定制与扩展而设计。</p>
  <p>
    <a href="https://github.com/zouv/desk-pins/releases/latest"><img src="https://img.shields.io/github/v/release/zouv/desk-pins?label=release&sort=semver" alt="Release"></a>
    <img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20x64-0078D4?logo=windows&logoColor=white" alt="Platform">
    <img src="https://img.shields.io/badge/.NET%20Framework-4.8-512BD4?logo=dotnet&logoColor=white" alt=".NET Framework 4.8">
    <img src="https://img.shields.io/badge/C%23-WPF-239120?logo=csharp&logoColor=white" alt="C# / WPF">
    <img src="https://img.shields.io/badge/status-development-orange" alt="Status: development">
    <a href="#许可证"><img src="https://img.shields.io/badge/license-not%20chosen-lightgrey" alt="License: not chosen"></a>
  </p>
</div>

---

**DeskPins（桌钉）** 是一款面向 Windows 10 / 11 x64 的独立桌面便签应用，使用 C# / WPF / .NET Framework 4.8 构建。它以 Zhorn Stickies 10.2a 官方帮助文档为功能参考，独立实现富文本、图片、提醒、堆叠、加密、备份与本地 API，重点关注启动速度、常驻占用和可靠保存。

> [!NOTE]
> 当前为开发版 **0.7.6**，核心工作流已可用；完整复刻与真实桌面视觉验收仍在进行中。这是开发版软件，升级或迁移前请先备份数据。

## 目录

- [当前状态](#当前状态)
- [功能特性](#功能特性)
- [快速开始](#快速开始)
- [使用](#使用)
- [开发](#开发)
- [开发命令（manager.sh）](#开发命令managersh)
- [项目结构](#项目结构)
- [文档](#文档)
- [参与贡献](#参与贡献)
- [许可证](#许可证)
- [致谢](#致谢)

## 当前状态

DeskPins 目前处于 **0.7.6 开发版**：独立便签、托盘、富文本 / 图片编辑、Markdown、收藏与加密、提醒、附着、备份、网络 / 邮件发送与扩展接口均已有可构建实现。完整复刻仍在进行，真实桌面视觉验收、原版文件与外部互通验证尚未完成；功能完成度与验证证据见 [功能对照](docs/03-功能对照.md)，计划见 [路线图](ROADMAP.md)。

最新安装包见 [Releases](https://github.com/zouv/desk-pins/releases/latest)。

## 功能特性

- **独立便签窗口**：无边框窗口，可拖动、缩放、卷起、吸附与多屏显示；支持置顶、透明度、点击穿透、内容锁定与秘密模式。
- **富文本与图片**：RTF 编辑，支持字体、段落、列表、对齐、链接、查找与高亮；图片便签支持画笔、形状、文字、选区、裁剪与旋转。
- **Markdown 工作流**：行首标记自动转换、行内格式、纯文本粘贴渲染与右键 Markdown 菜单，支持 `.md` 导入导出；便签仍以 RTF 保存。
- **管理便签（Manage Notes）**：分类导航、三栏 / 两栏布局、搜索、月历、文件夹、堆叠、标签、收藏与 Closed 恢复；关闭管理器后记住导航状态。
- **提醒与自动化**：绝对 / 相对时间、每天 / 每周 / 每月 / 每年 / 固定间隔重复、闹钟、休眠、稍后提醒与窗口附着。
- **数据与安全**：SQLite 事务保存、约 600 ms 自动保存、完整 / 合并 / 选择性恢复、加密收藏文件夹，以及 Stickies v10 非加密数据导入。
- **系统集成**：托盘、单实例、全局热键、中英文界面、JSON 皮肤、Named Pipe / 命令行 API，以及 AutoHotkey 等外部工具的隐藏窗口消息控制。
- **免安装与便携**：解压即用，默认数据位于 `%LOCALAPPDATA%\DeskPins`，可用 `--data-dir` 指定独立数据目录。

> 以上为已实现范围。原版加密数据迁移、皮肤 / 语言文件兼容与外部协议互通等仍在路线图中，详见 [功能对照](docs/03-功能对照.md)。

## 快速开始

### 下载

1. 打开 [Releases](https://github.com/zouv/desk-pins/releases/latest)。
2. 选择下载：
   - `DeskPins_<version>_x64-setup.exe`：安装版，per-user 安装到 `%LOCALAPPDATA%\Programs\DeskPins`，无需管理员权限，提供开始菜单 / 可选桌面快捷方式与卸载入口。
   - `DeskPins_<version>_x64-unpack.zip`：免安装版，解压后双击 `DeskPins.exe`。

安装版与免安装版共用默认数据目录 `%LOCALAPPDATA%\DeskPins`。如需使用独立或便携数据目录：

```powershell
.\DeskPins.exe --data-dir "C:\path\to\notes"
```

需要校验下载文件时，可对照 Release 中的 `SHA256SUMS.txt` 检查压缩包 SHA256：

```powershell
Get-FileHash .\DeskPins_0.7.6_x64-unpack.zip -Algorithm SHA256
```

> 不要与原版 Stickies 共享数据库；升级或迁移前请先备份当前数据。

### 从源码构建

需要 Windows 10 / 11 x64、.NET SDK、.NET Framework 4.8 Developer Pack，以及 PowerShell 7 或 Windows PowerShell 5.1。`manager.sh`、`check-docs.sh` 和 `verify.bat` 还需要 Git for Windows 提供的 bash。

```powershell
git clone https://github.com/zouv/desk-pins.git
cd desk-pins
.\build.bat
.\run.bat
```

也可以双击 `dev.bat` 一步构建并启动（会先强制关闭正在运行的 DeskPins），或在 Git Bash 中执行 `sh manager.sh build` / `sh manager.sh run`。

## 使用

### 常用操作

- 双击托盘图标新建便签，单击前置；右键菜单提供新建、显隐、管理与设置。
- 拖动标题栏移动窗口，拖动边缘缩放，双击标题栏卷起。
- 文本便签右键菜单提供格式、Markdown、段落、插入、查找与高亮；修改约 600 ms 后自动保存。
- 关闭便签会进入「已关闭」，可从管理器恢复；永久删除需要确认。
- 文本便签支持 Markdown 行首标记自动转换与纯文本粘贴渲染，可在设置中关闭「Markdown 自动格式化」。

### 常用快捷键

| 快捷键 | 操作 |
|---|---|
| `Ctrl+N` / `Ctrl+D` | 新建 / 关闭便签 |
| `Ctrl+T` / `Alt+R` | 置顶 / 卷起 |
| `Ctrl+Shift+L` | 锁定内容 |
| `Ctrl+M` / `Ctrl+O` | 管理便签 / 设置 |
| `Ctrl+Shift+A` / `Ctrl+L` / `Ctrl+Shift+O` | 闹钟 / 休眠 / 重复 |
| `Ctrl+Z` / `Ctrl+Shift+Z` | 撤销 / 重做 |
| `Alt+0`–`Alt+9` | 应用样式；选中文字时只改选区 |
| `Alt+F` / `Alt+V` | 复制 / 应用文字格式 |

> 全局热键默认关闭，可在设置中指定；完整快捷键与操作说明见 [使用说明](docs/02-使用说明.md)。

### 命令行与本地 API

DeskPins 通过当前用户的 Named Pipe 向正在运行的实例发送命令：

```text
DeskPins.exe --api "do new sticky Hello" --output "C:\path\to\result.txt"
DeskPins.exe --api "get desktop list" --output "C:\path\to\result.txt"
DeskPins.exe --api "do stickymenuadd custom 自定义动作" --output "C:\path\to\result.txt"
DeskPins.exe --api "get events" --output "C:\path\to\events.txt"
```

仅对已运行实例生效，未运行时不启动新实例；`--data-dir` 必须与目标实例一致。支持部分 Stickies 风格指令和菜单事件，完整原版 API 兼容尚待补齐，详见 [使用说明](docs/02-使用说明.md)。

## 开发

### 技术栈

| 层 | 选型 |
|---|---|
| 界面 | WPF，独立窗口与自定义标题栏 |
| 语言 / 运行时 | C# / .NET Framework 4.8 / x64 |
| 文本编辑 | WPF `RichTextBox` / `FlowDocument`，RTF 读写 |
| 存储 | 系统 `winsqlite3.dll` / SQLite，事务保存 |
| 系统集成 | Windows API：托盘、全局热键、窗口附着、点击穿透 |
| 扩展 | Named Pipe / 命令行 API、JSON 皮肤 |

### 架构

```mermaid
flowchart TD
    UI["WPF 便签 / 管理便签 / 设置 / 弹框"] --> HOST["AppHost<br/>窗口协调与系统服务"]
    HOST --> LIB["NoteLibrary<br/>便签状态与操作"]
    LIB --> REPO["NoteRepository<br/>SQLite / RTF 事务保存"]
    HOST --> SYS["Windows API<br/>托盘 / 全局热键 / 窗口附着 / IPC"]
    LIB --> EXT["网络 / 邮件 / 本地 API"]
```

历史便签只加载元数据，界面与内容按需创建，桌面窗口按帧逐张恢复。更完整的模块职责、任务路由与接口契约见 [ARCHITECTURE.md](ARCHITECTURE.md)。

## 开发命令（manager.sh）

在 Git Bash 中执行 `sh manager.sh <命令>`。Windows 下双击 `build.bat` / `test.bat` / `verify.bat` / `dev.bat` / `run.bat` / `package.bat` 会调用同一组 PowerShell 脚本，构建、运行、测试与打包不依赖 Git Bash。

| 命令 | 说明 |
|---|---|
| `build` | 构建 WPF Release 应用 |
| `test` | 构建并运行核心与 WPF 回归 |
| `verify` | 构建、回归和文档检查 |
| `dev` | 构建并启动开发版 |
| `run` | 启动已构建应用 |
| `package` | 生成 `dist/dev` 调试包、`dist/release` 免安装包与 per-user setup（含 SHA256） |
| `benchmark` | 用独立数据测量启动与内存 |
| `smoke` | 用独立数据验证免安装包启动和单实例导入 |
| `check-docs` | 检查协作文档（可传 `--strict`） |

`sh manager.sh verify` 会执行 Release 构建、独立临时数据回归与文档检查；`package` 会在运行中的 DeskPins 上先询问是否关闭，取消则退出。打包产物与前置条件见 [使用说明](docs/02-使用说明.md)。

## 项目结构

```text
src/DeskPins.Core/     # 模型、状态、SQLite、加密、重复规则、传输与 Stickies 导入
src/DeskPins.App/      # WPF 入口、编辑器、管理器、设置、托盘与 IPC
tests/DeskPins.Tests/  # 无第三方框架的 STA 回归测试
scripts/               # PowerShell 构建、运行、测试、打包、基准与冒烟
arch/                  # 按模块拆分的代码链路图谱
docs/                  # 使用说明、功能对照、技术栈与第三方依赖
assets/                # 自制图标与 JSON 皮肤示例
```

## 文档

| 文档 | 内容 |
|---|---|
| [使用说明](docs/02-使用说明.md) | 运行、打包、便签 / 管理器操作与格式边界 |
| [功能对照](docs/03-功能对照.md) | Stickies 10.2a 功能范围、实现状态与验证证据 |
| [技术栈与性能](docs/01-技术栈说明.md) | 技术选型、模块职责与当前性能基准 |
| [第三方依赖](docs/04-第三方依赖.md) | NuGet 依赖与许可证 |
| [代码架构](ARCHITECTURE.md) | 代码导航、模块职责、接口契约与易踩坑 |
| [开发路线图](ROADMAP.md) | 里程碑、优先级与完成度 |
| [更新日志](CHANGELOG.md) | 各版本使用者可感知的变化 |
| [协作指南](AGENTS.md) | 文档体系与开发规则 |
| [进行中状态](HANDOFF.md) | 当前断点与下一步 |

## 参与贡献

欢迎通过 [Issues](https://github.com/zouv/desk-pins/issues) 报告问题或提出建议，也欢迎提交 Pull Request。

- 提交前请运行 `sh manager.sh verify`（Release 构建 + 回归 + 文档检查）或双击 `verify.bat`，确认全部通过。
- 改动代码结构时，同步更新 [ARCHITECTURE.md](ARCHITECTURE.md) 与相关文档；使用者可感知的变化记入 [CHANGELOG.md](CHANGELOG.md)。
- 测试必须使用独立临时数据；不要提交真实便签、数据库、日志、密钥或任何个人信息。
- 请勿在 Issue / PR 中粘贴含个人信息的截图或真实数据。

## 许可证

本项目尚未添加 `LICENSE` 文件，默认保留所有权利。第三方依赖及其许可证见 [docs/04-第三方依赖.md](docs/04-第三方依赖.md)。

## 致谢

- [Zhorn Stickies](https://www.zhornsoftware.co.uk/stickies/) 为功能与交互提供参考；DeskPins 是独立实现，与 Zhorn Software 无隶属关系，Stickies 名称归其所有者。
- [Markdig](https://github.com/xoofx/markdig)（BSD-2-Clause）提供 Markdown 解析。
- [.NET Foundation](https://dotnetfoundation.org/) 提供的 `System.Buffers`、`System.Memory`、`System.Numerics.Vectors` 与 `System.Runtime.CompilerServices.Unsafe`（MIT）。
