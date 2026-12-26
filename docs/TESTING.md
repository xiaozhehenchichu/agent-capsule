# 构建与测试 AgentCapsule

[返回首页](../README.md)　·　[安装指南](INSTALL.md)　·　[测试用例](../tests/)

所有命令从仓库根目录运行。修改 `wsl/files/` 内脚本后请保留 LF 换行并同步更新 `wsl/install.py` 的 `HASHES`。

## Windows

```powershell
.\windows\build.ps1 -Test
```

脚本使用 `/warnaserror+` 与 `/win32icon:windows\agent-capsule.ico` 编译 `windows/bin/AgentCapsule.exe`，随后编译并运行 `tests/SourceTests.cs` 验证：
- `source.conf` 严格校验（拒绝 `root`、空格、特殊字符与多余字段）
- `SnapshotBootstrap` / `SendBootstrap` 参数化与离线防冷启
- `AGENTCAPSULE1` 协议解析（`panel` / `event` / `ready` / `prompt` / `opt` / `usage` / `same:<tag>`）
- 禁用文案检查（零“回复”字样）、`Journal` 与 `Prefs` 往返、状态跃迁检测、`SafeTrayText` 截断、JSON 转义及 6 态托盘图标生成释放

## Linux / WSL

```bash
/usr/bin/python3 -I -B tests/wsl_test.py
```

测试完全在临时 `HOME` 与独立 `TMUX_TMPDIR` / socket 下运行，覆盖：
- Bash 与 Python 语法检查
- 从 `windows/Source.cs` 提取 `SnapshotBootstrap` 与 `SendBootstrap` 并校验含空格主目录与用户不匹配拒绝
- `wsl/install.py` 的 `check`、冲突保护、符号链接保护、幂等安装与 `rollback`
- 默认按需启动（`--detached` 不启动 `AGY` / `Codex`）与 `Home` 界面 `Enter` 按需拉起
- `status.py` 状态钩子、重启保留终态/过滤旧启动活跃态、菜单识别与 Codex Command Center / AGY Layer-2 / 正文防误判
- 隔离 tmux 下的 `choice` 点选、UTF-8 中文简短回复与 Layer-2 拦截
- `agent-capsule-tokens` 与 `bridge.py` `same:<tag>` 缓存同步
