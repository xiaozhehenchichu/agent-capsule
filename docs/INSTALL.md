# 安装与回退

[首页](../README.md)　·　[WSL](#wsl)　·　[状态钩子](#状态钩子)　·　[Windows](#windows)　·　[回退](#回退)

所有命令都从**仓库根目录**运行。先在目标 WSL 用户下安装工作台，确认能读到本地快照，再构建 Windows 状态灯。

| 环境 | 准备工作 |
| --- | --- |
| WSL | 普通 Linux 用户、Bash、Python 3.9+（含 curses）、tmux、GNU coreutils、find、grep、ps、watch。推荐 UTF-8 终端。Git 可选。 |
| AGY 与 Codex | 自行安装并分别登录支持 `agy --sandbox agentview` 和 `codex agents` 的 CLI。工作台从 `~/.local/bin`、`/usr/bin`、`/bin` 查找工具。 |
| Windows | Windows 11 x64、当前版 WSL、.NET Framework 4.8 和 64 位 C# 编译器。 |

本仓库提供源码与模板。请只在信任的工作区使用。安装器不会联网下载依赖、修改登录项或自动信任钩子。

## WSL

在目标发行版中运行 `id -un` 确认用户名，核对 `$HOME` 是该用户在 Linux 登记的真实主目录。使用普通用户，不要加 sudo。

**先检查目录和文件冲突。**

```bash
/usr/bin/python3 -I -B wsl/install.py check
```

确认检查结果后安装。已有同内容文件会保留。遇到不同内容或路径中的符号链接时会停止。

```bash
/usr/bin/python3 -I -B wsl/install.py install
~/.local/bin/pane-beacon --check
/usr/bin/python3 -I -B "$HOME/.local/lib/pane-beacon/status.py" snapshot
```

`--check` 只确认工具能被找到。最后一条命令应输出 `PANEBEACON1` 和两条面板记录。首次运行尚无事件很正常。

<details>
<summary>安装器会写入哪些位置？</summary>

| 位置 | 内容 |
| --- | --- |
| `~/.local/bin/pane-beacon` | [工作台入口](../wsl/files/bin/pane-beacon) |
| `~/.local/lib/pane-beacon/` | [首页](../wsl/files/lib/pane-beacon/home.py)与[状态适配器](../wsl/files/lib/pane-beacon/status.py) |
| `~/work` | 项目根目录，缺少时创建 |
| `~/.local/state/pane-beacon/` | 权限为 700 的本地状态目录 |
| `~/.local/share/pane-beacon/installed.json` | 仅在新装脚本时创建的回退清单 |

可直接审阅[安装器源码](../wsl/install.py)。

</details>

## 状态钩子

不启用钩子也能看到面板开关。若要显示轮次状态，请先阅读[安全与数据边界](../SECURITY.md)，在仓库外备份目标机的原配置。只合并缺少的命令组，不要覆盖其他条目。

| 工具 | 手动启用 |
| --- | --- |
| [AGY 模板](../wsl/templates/AGY.hooks.json.example) | 在 CLI 支持的自定义根目录中编辑 `hooks.json`，项目级位置可能是 `.agents/`。合并顶层 `pane-beacon` 条目。确认命令与作用范围后，把该条目的 `enabled` 改成 `true`。监听 PreInvocation 和 Stop。 |
| [Codex 模板](../wsl/templates/Codex.hooks.json.example) | 在 Codex 用户配置根目录的 `hooks.json` 中，将四个事件的命令组分别合入对应数组。按 CLI 提示自行审核信任。未确认时保持禁用。PermissionRequest 只产生待定状态。 |

模板用双引号保护 `$HOME`，要求 CLI 支持以当前用户的 POSIX shell 执行命令。钩子目录和事件格式可能随版本变化，请核对本机 CLI 说明。不要提交已填写的配置或备份。

## 进入工作台

在 tmux 外的 WSL 终端运行 `~/.local/bin/pane-beacon`。如果 `~/.local/bin` 已在 PATH 中，可直接运行 `pane-beacon`。它会启动或复用两个工具。项目限定在 `~/work` 下，按一级目录复用会话。传入的目录名若包含空格，请加引号。

| 操作 | 按键 |
| --- | --- |
| 在 Home 选择 AGY、Codex、Code 或 Processes | 方向键选择，回车进入 |
| 回到 Home | F6，或 Ctrl+B 后按 H 或 G |
| 选择窗口 | Ctrl+B 后按 W |
| 从 AGY 或 Codex 回到 Home | Ctrl+Q |
| 暂离，后台继续运行 | 在 Home 按 Ctrl+Q，或 Ctrl+B 后按 D |

Code 和 Processes 保留自身的 Ctrl+Q 行为。Home 只展示窗口开关，不抓取终端文字。

`--list` 列出项目，`--preview` 查看静态菜单，`--detached` 启动后台工作台。工作台和状态程序共用独立的 `pane-beacon` 套接字，请保持 tmux 的默认临时目录。

## Windows

在 Windows PowerShell 中从仓库根目录运行以下命令。构建使用本地编译器，请遵循本机脚本执行策略。

```powershell
.\windows\build.ps1 -Test
wsl.exe --list --verbose
if (-not (Test-Path .\windows\bin\source.conf)) {
    Copy-Item .\windows\source.conf.example .\windows\bin\source.conf
}
```

第一次运行时会复制[空白模板](../windows/source.conf.example)。编辑 EXE 旁的 `windows\bin\source.conf`，按顺序填写两行 UTF-8 文本，等号两侧不加空格。

| 配置行 | 取值 |
| --- | --- |
| `distribution=` | 发行版的精确名称。1–63 个 ASCII 字符，首字符为字母或数字，其余可含点、下划线和短横线。暂不支持空格。 |
| `user=` | 目标 Linux 用户名。1–32 个 ASCII 字符，以小写字母或下划线开头，后续可用小写字母、数字、下划线、短横线。禁止 root。 |

目标环境正常运行后，双击 `windows\bin\PaneBeacon.exe`。单击展开或收起，拖动换位置，右键切换置顶、重置位置或退出。退出状态灯不关闭工作台。修改来源后程序会重新读取配置。

| 状态 | 优先检查 |
| --- | --- |
| 未配置 | 配置文件是否在 EXE 旁，字段顺序和字符是否符合要求 |
| 离线 | 目标发行版是否正在运行，名称是否一致 |
| 未知 | 用户是否正确，在该用户的 WSL 终端重新执行上面的 snapshot 命令 |
| 面板已打开但无事件 | CLI 是否识别并启用了对应钩子，近期是否在 `~/work` 内产生过有效事件 |

## 回退

1. 右键退出 Windows 状态灯，移除本次手动新增的钩子条目。
2. 保存工作，正常结束不再使用的会话。暂离不会结束后台任务。
3. 在目标 WSL 用户的仓库根目录运行下列命令。

```bash
/usr/bin/python3 -I -B wsl/install.py rollback
```

回退只移除安装器新增且内容仍相同的脚本。已修改的文件会阻止回退。状态目录、项目和既有设置保留。Windows 构建目录可自行保留或移除。

[返回首页](../README.md)　·　[构建与测试](TESTING.md)
