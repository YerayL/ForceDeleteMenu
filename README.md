# ForceDeleteMenu · 强制删除

给 Windows 文件资源管理器的文件和文件夹右键菜单添加 **强制删除**。工具会在删除前检查占用，列出相关进程的名称和 PID，等你确认后再处理。

**[下载安装程序（x64）](https://github.com/YerayL/ForceDeleteMenu/releases/latest/download/ForceDeleteMenu-Setup-x64.exe)** · [SHA256SUMS.txt](https://github.com/YerayL/ForceDeleteMenu/releases/latest/download/SHA256SUMS.txt) · [发布记录](https://github.com/YerayL/ForceDeleteMenu/releases)

> [!WARNING]
> 文件会被永久删除，不经过回收站。删除文件夹时，其中的子项也会被删除。强制结束进程可能导致该程序中其他文档的未保存内容一并丢失。请先保存工作，核对完整路径和进程列表。

## 安装和卸载

适用于 Windows 10 / 11 x64，需安装 .NET Framework 4.8 或更高版本。已在 Windows 11 x64 上测试。

1. 下载 `ForceDeleteMenu-Setup-x64.exe`。如需在另一台电脑安装，只需复制这一个文件。
2. 双击安装程序，点击 **安装**。程序安装在 `%LOCALAPPDATA%\ForceDeleteMenu`，右键菜单仅对当前 Windows 账户生效。
3. 需要修复或移除菜单时，再次运行安装程序，选择 **修复** 或 **卸载**。

<img src="docs/install.png" alt="强制删除单文件安装界面" width="468">

安装包未进行代码签名。请从本项目的 Releases 下载。在安装程序所在目录打开 PowerShell，运行以下命令，并将输出的哈希值与同一版本的 `SHA256SUMS.txt` 中对应的值比较。

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath .\ForceDeleteMenu-Setup-x64.exe
```

## 使用

1. 选中单个文件或文件夹。Windows 11 右键选择 **显示更多选项 → 强制删除**，Windows 10 右键选择 **强制删除**。
2. 核对目标路径和删除范围。如果出现占用进程，建议先保存工作并正常关闭相关程序，再点击 **重新检查**。
3. 没有占用时点击 **永久删除**。若仍有占用，确认可以关闭列出的程序后，再点击 **结束进程并删除**。若要放弃，请在执行前点击 **取消**。

## 限制与风险

- 仅处理本地磁盘和可移动磁盘中的项目。工具会拒绝删除磁盘根目录、Windows 目录及其内容，以及部分重要目录。
- 遇到符号链接或目录联接时，只尝试删除链接本身，不递归进入链接目标。上级路径包含重解析点时，请从实际位置选择项目。
- 只尝试结束当前账户、当前会话中可识别且允许结束的进程。文件资源管理器、系统关键进程和其他用户的进程受保护。部分占用需要手动解除。
- 遇到权限不足时，工具可能提供 **以管理员身份重试**。提升权限后仍需确认，且无法保证删除成功。
- 递归删除不能回滚。中途停止、权限不足或出现新的占用时，部分子项可能已经删除。

## 从源码构建

在 Windows x64 上安装 .NET Framework 4.8 后，从项目根目录打开 PowerShell 并运行以下命令。

```powershell
.\build.ps1
.\tests\run.ps1
```

构建脚本在 `dist\` 下生成单文件安装程序 `ForceDeleteMenu-Setup-x64.exe`，其中包含主程序 `ForceDeleteMenu.exe`。第二条命令运行测试。

测试会在临时目录中创建专用文件和子进程，检查只读文件、独占文件、带子项的目录和占用进程变更。仅打包已构建并核验过的 `dist\ForceDeleteMenu.exe` 时，可运行 `.\build.ps1 -PackageOnly`。

## 实现说明

- `src/Engine.cs` 先扫描选中项，确认后复核文件标识和占用进程的启动时间，再通过文件句柄执行删除。
- `src/Native.cs` 通过 `NtQueryInformationFile` 查询占用进程。此接口的信息类别可能受系统和文件系统限制。无法识别占用者时，工具停止操作。
- `setup/MenuPackage.cs` 将程序写入当前账户的本地应用目录，在 `HKCU\Software\Classes` 下分别注册文件与目录的菜单命令。

## 许可证

[MIT](LICENSE)
