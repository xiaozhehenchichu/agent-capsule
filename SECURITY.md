# PaneBeacon 的安全与信任边界

## Windows 侧

请将 `PaneBeacon.exe` 与 `source.conf` 放在仅本人可写的本地目录，并仅指向本人信任的 WSL 发行版与普通用户（禁止 `root`）。

- **来源校验**：`source.conf` 仅接受 `distribution=` 与 `user=` 两行（<= 256 字节、拒绝符号链接、空格与命令元字符）。缺失或无效时不执行任何 `wsl.exe` 调用。
- **防冷启动**：查询快照与发送操作前都会先执行 `wsl.exe --list --running --quiet`；目标发行版未运行时直接返回离线，绝不冷启动 WSL。
- **固定引导代码**：通过显式 `--distribution` / `--user` 参数运行隔离模式 Python（`-I -B`），校验 Linux 用户名、UID、非符号链接主目录及脚本归属后，分别调用 `~/.local/lib/pane-beacon/bridge.py`（只读快照与 Token 统计）或 `~/.local/lib/pane-beacon/status.py send`（仅在用户主动点击选项或回车发送时调用）。
- **零弹窗**：源码不包含 `ShowBalloonTip` 或 `MessageBox`，所有状态与发送结果均在胶囊内静默展示。

## 快照协议（`PANEBEACON1`）

快照由制表符分隔的文本行组成：

1. 首行 `PANEBEACON1`。
2. 两行 `panel`（`AGY` / `Codex` 面板开关 `0`/`1`）。
3. 零至八行 `event`（工具名、8 位十六进制关联片段、状态枚举、Unix 秒数）。
4. 可选的 `ready`（`ok` / `layer2` / `welcome`）及内存解析的底部交互区 `prompt` / `opt` 行。
5. 可选的一行 `usage`（日期、只读 Codex SQLite 累计计数、20 位哈希或 `same:<tag>` 缓存命中与 8×8 Token 汇总数组）。

状态枚举仅接受 `working`、`pending`、`reply`、`interrupted`、`error`、`ended`、`unknown`，UI 统一显示为 `执行中` / `等待中` / `已完成` / `已中断` / `异常` / `已结束` / `超时`。

## 交互发送安全守卫

- **防误判**：忽略普通编号正文、`>` 引用块以及带有 `? help` / `enter open` / `alt+]` / `^x a focus` 等列表特征的会话目录（避免误把 Codex Command Center 或 AGY Layer-2 列表识别为菜单）。
- **指纹校验**：发送 `choice` 或 `cancel` 前重新抓取活体窗格并核对 `prompt_hash`；界面变化即拒绝（`stale_prompt`）。
- **高危确认**：涉及 `allow` / `trust` / `permission` / `hooks need review` / `execute` / `delete` / `授权` / `信任` / `执行命令` / `删除` 等选项会标记 `risky=1`，Windows 界面要求 5 秒内二次点击确认。
- **文本保护**：剔除控制字符、限制 500 字，并在登录/工作区信任页、Layer-2 会话列表或存在待选菜单时拒绝发送。

## 隐私与本地数据

- 状态文件（`~/.local/state/pane-beacon/*.json`）仅存 `{boot, state, ts}`，不保存对话正文。
- Token 账本仅统计数值字段（输入、输出、缓存读/写与耗时）；读取 Codex `state_5.sqlite` 时启用 `mode=ro`、`pragma query_only=on`、`trusted_schema=off` 及 SQLite authorizer 白名单，绝不读取任何文本列。
- 终端底部交互区仅在内存中用于识别当前待选项，绝不落盘。

## 分享前检查

请勿提交 `source.conf`、`capsule-prefs.ini`、`token-daily.tsv`、`hooks.json`、任何 `*.exe` 构建产物、密钥、日志或包含真实会话的截图。
