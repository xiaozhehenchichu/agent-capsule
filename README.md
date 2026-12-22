# PaneBeacon

**在 WSL 操作会话，在 Windows 一眼看进度。**

PaneBeacon 是给 Windows 上使用 WSL 的开发者准备的本地终端会话工作台和只读桌面状态灯。仓库名为 `pane-beacon`。这是源码预览，接口和安装布局仍可能调整。

在 WSL 运行 `pane-beacon`，用方向键选 AGY 或 Codex，按回车进入。切到编辑器时，Windows 桌面上的一行胶囊仍能显示最近的轮次状态。单击展开可看面板开关和事件时间。输入、审批、查看对话和确认交付结果都在 WSL 完成。Windows 不向会话发送指令、不代批、不显示对话。

| 看到的提示 | 可以判断什么 |
| --- | --- |
| 面板已打开 · 无事件 | 检测到对应进程，尚未读到有效轮次事件 |
| 运行中 | 收到了开始事件 |
| 待定 | 可能在等待输入或处理后台任务 |
| 已回复 | 这一轮回复结束。工程是否成功仍需检查产物与测试 |
| 未配置、离线、未知 | 检查本地配置、发行版运行状态或快照读取情况 |

## 为什么做 PaneBeacon

我平时在 WSL 里跑 Codex 的 Dot 会话。切回 Windows 继续做别的事后，看不到终端，就很难判断刚才那轮到底还在跑、在等输入，还是已经回复了。为了确认一次，我得切回 WSL 找到原窗口。PaneBeacon 就是为了解决这件小事：**不用切回终端，也能先看一眼状态；需要介入时，再回原会话。**

WSL 工作台负责打开和切换 AGY／Codex 会话；Windows 胶囊只显示本地状态快照。它不读聊天正文、不发指令，也不自动批准操作。状态取决于本地 CLI 是否发出事件：没有事件就不猜，收到「已回复」也只表示本轮回复结束，不代表代码正确或测试通过。

**Why I built it:** I run my Codex Dot sessions in WSL. Once I switch back to Windows, I can’t tell at a glance whether a turn is still running, waiting, or has replied. PaneBeacon puts that signal on the desktop and leaves all session controls in WSL. A reply is not proof that the work passed.

## 使用前

Windows 11 x64、当前版 WSL、.NET Framework 4.8 及其 64 位 C# 编译器。Linux 侧需要普通用户、Bash、Python 3.9+（含 curses）、tmux、GNU coreutils、find、grep、ps 和 watch。推荐 UTF-8 终端。Git 可选。

完整工作台需要自行安装并分别登录支持 `agy --sandbox agentview` 与 `codex agents` 的工具。入口从用户的 `~/.local/bin`、`/usr/bin`、`/bin` 查找。请只在可信任的本地工作区使用。仓库不附带这些工具、运行时、账号或项目。没有自动下载、自动信任或开机启动步骤。

## 1. 选择 WSL 用户并安装

在**目标发行版的目标普通用户**终端中进入源码根目录。确认 `id -un` 显示预期用户，`$HOME` 是该用户在 Linux 中登记的真实主目录。不要使用 sudo。先检查，再自行执行安装。

```bash
/usr/bin/python3 -I -B wsl/install.py check
/usr/bin/python3 -I -B wsl/install.py install
~/.local/bin/pane-beacon --check
/usr/bin/python3 -I -B "$HOME/.local/lib/pane-beacon/status.py" snapshot
```

安装器在当前 HOME 下安装 `~/.local/bin/pane-beacon` 和 `~/.local/lib/pane-beacon/` 中的两个 Python 文件。它按需创建 `~/work`、权限为 700 的状态目录和仅记录新装文件的回退清单。已有同内容文件会保留，遇到内容冲突或路径中的符号链接会停止。检查命令只检查工具能否找到，不检查账号登录。

快照应以 `PANEBEACON1` 开头，后接两条面板记录。此时没有事件也正常。若需要轮次状态，请按下节在各自 CLI 中启用。

## 2. 有选择地启用状态钩子

先审阅 [状态适配器](wsl/files/lib/pane-beacon/status.py) 和 [事件模板](wsl/templates)。在本地备份已有配置。模板只供手动合并，安装器不会复制它们。不要把已有配置或备份放入仓库。

- **AGY**　若所用版本支持自定义根目录中的 `hooks.json`，将 `AGY.hooks.json.example` 的顶层 `pane-beacon` 条目并入该文件。项目级目录可能为项目下的 `.agents/`。确认作用范围和命令后，手动把该条目的 `enabled` 改成 `true`。监听 PreInvocation 和 Stop。
- **Codex**　将 `Codex.hooks.json.example` 里四个事件的命令组分别加入用户 hooks 配置对应数组，常见位置为 Codex 用户配置根目录下的 `hooks.json`。已有相同命令时不要重复追加。按本地 CLI 的提示审核信任，未确认时保持禁用。PermissionRequest 只产生待定状态。

模板用双引号保护 `$HOME`，要求 CLI 支持以当前用户的 POSIX shell 执行命令。CLI 版本、钩子目录和事件格式可能变化，应以所用版本的说明为准。未启用钩子时仍可查看面板。详情见 [安全与数据边界](SECURITY.md)。

## 3. 进入工作台

在 tmux 外的 WSL 终端运行 `~/.local/bin/pane-beacon`。若该目录已在 PATH 中，可直接用 `pane-beacon`。这会启动或复用两个工具。项目限定在 `~/work` 下，默认按一级目录复用会话。可传项目目录名，包含空格时请加引号。

- Home 里用方向键和回车进入 AGY、Codex、Code 或 Processes。首页仅显示窗口开关，不抓取终端文字。
- F6 或 Ctrl+B 后按 H、G 返回 Home。Ctrl+B 后按 W 选窗口。在 AGY 或 Codex 按 Ctrl+Q 返回 Home，在 Home 按 Ctrl+Q 暂离。Ctrl+B 后按 D 也会暂离，后台仍运行。Code 和 Processes 保留自身按键行为。
- `--list` 列出项目，`--preview` 查看静态菜单，`--detached` 启动后台工作台。使用默认 tmux 临时目录。工作台与状态脚本共用独立的 `pane-beacon` 套接字。

## 4. 构建并连接 Windows

在 Windows PowerShell 的源码根目录执行。构建不联网。请遵循本机的脚本执行策略。

```powershell
.\windows\build.ps1 -Test
wsl.exe --list --verbose
if (-not (Test-Path .\windows\bin\source.conf)) { Copy-Item .\windows\source.conf.example .\windows\bin\source.conf }
```

**仅在首次配置且目标文件不存在时复制模板。** 此后直接编辑 EXE 旁的 `source.conf`。UTF-8 文本严格两行，按顺序填写 `distribution=` 后的精确发行版名称和 `user=` 后的 Linux 用户名，等号两侧不加空格。仓库模板留空，不猜测默认值。

- 发行版为 1–63 个 ASCII 字符，以字母或数字开头，后续可用字母、数字、点、下划线、短横线。名称含空格的发行版暂不支持。
- 用户名为 1–32 个 ASCII 字符，以小写字母或下划线开头，后续可用小写字母、数字、下划线、短横线。禁止 root。
- 在目标环境正常运行后双击 `windows\bin\PaneBeacon.exe`。单击展开，拖动换位置，右键切换置顶、重置位置或退出。退出状态灯不关闭工作台。修改来源后会重新读取，禁止把填过值的配置提交到仓库。

## 回退与验证

先退出状态灯，手动移除自己新增的钩子条目。自行保存工作并正常结束不再使用的终端会话。暂离不会结束任务。回到源码根目录运行 `/usr/bin/python3 -I -B wsl/install.py rollback`，只移除安装器新增且内容仍匹配的脚本。已更改文件会阻止回退。保留状态目录、用户项目和既有设置。Windows 构建目录可自行保留或移除。

[测试方法与覆盖范围](TESTING.md) · [源码和外部依赖](NOTICE.md) · [MIT 许可证](LICENSE)
