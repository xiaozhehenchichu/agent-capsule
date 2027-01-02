# 安装与回退

[返回首页](../README.md)　·　[构建与测试](TESTING.md)　·　[安全说明](../SECURITY.md)

## WSL

在普通 WSL 用户下（不要使用 `sudo`）从仓库根目录执行：

```bash
/usr/bin/python3 -I -B wsl/install.py check     # 仅检查冲突，不写入
/usr/bin/python3 -I -B wsl/install.py install   # 安装 5 个脚本并记录 SHA-256
```

安装内容：
- `~/.local/bin/agent-capsule`：按需工作台入口（`AGENT_CAPSULE_EAGER_AGENTS=0` 默认懒启动，设为 `1` 可预启动 `AGY` / `Codex`；`AGENT_CAPSULE_PREVIEW_PROTECT_BUSY=1` 默认开启 AGY 运行中自动预览防断流保护；支持 `Ctrl+b A` 与首页 `a`/`w` 管理多达 6 个独立 AGY 保活窗格）
- `~/.local/bin/agent-capsule-tokens`：Token 记账与统计插件
- `~/.local/bin/agent-capsule-mobile`：手机端远程控制与监测服务（默认监听 `127.0.0.1:8765`）
- `~/.local/lib/agent-capsule/home.py`：单列 `Home` 面板（含实时 Token 条、单项目隔离与手机远程入口）
- `~/.local/lib/agent-capsule/status.py`：状态钩子、防误触待选项识别与安全 `send`
- `~/.local/lib/agent-capsule/bridge.py`：供 Windows 读取的只读桥接器

### 状态钩子

可参考 [AGY 模板](../wsl/templates/AGY.hooks.json.example) 与 [Codex 模板](../wsl/templates/Codex.hooks.json.example) 审核后按需合并到对应 CLI 配置中。

## Windows

1. 在 Windows PowerShell 中编译（需要 .NET Framework 4.x `csc.exe`）：

   ```powershell
   .\windows\build.ps1 -Test
   ```

2. 将 `windows\source.conf.example` 复制为 `windows\bin\source.conf`，填入目标发行版与非 `root` Linux 用户名：

   ```ini
   distribution=YourDistroName
   user=your_linux_user
   ```

3. 双击运行 `windows\bin\AgentCapsule.exe`：
   - 单击胶囊展开/收起，拖动自动吸附边缘，右键菜单可切换开机自启、置顶、隐藏到托盘、重置位置或退出。
   - 展开面板可查看 AGY / Codex 实时状态、Token 统计（今日 / 近 7 天 / 累计 / 每日明细）、可点击待选项与简短回复栏。

## Android 原生小应用（APK）

1. **直接安装**：从 [GitHub Releases](https://github.com/xiaozhehenchichu/agent-capsule/releases) 下载已签名的 `AgentCapsule.apk`（仅需 `INTERNET` 与 `ACCESS_NETWORK_STATE` 权限，支持 Android 7.0 / API 24 及以上）。
2. **本地一键构建与签名**（需要 OpenJDK 11 + Python 3；脚本会自动按 SHA-1 校验下载官方 Android SDK `build-tools 33.0.3` 与 `platform android-33` 至 `~/.local/share/agent-capsule/android-sdk/`，签名密钥本地生成在 `~/.local/state/agent-capsule/`，绝不入库）：

   ```bash
   /usr/bin/python3 android/build.py build
   ```

3. **ADB USB 直连测试与一键配对**：

   ```bash
   /usr/bin/python3 android/build.py adb-test
   ```

   连接开启 USB 调试的手机后，该命令会自动配置 `adb reverse tcp:8765 tcp:8765`、安装 `AgentCapsule.apk`、读取本地 `mobile.key` 自动配对拉起，并检查 `logcat` 是否零崩溃。

4. **Wi-Fi 局域网 / 异地组网**：右键 Windows 胶囊开启「手机远程中继 (LAN :8766)」或运行 `windows/mobile-bridge.ps1`；在 App 连接面板粘贴 `http://<电脑局域网IP>:8766/pair?token=<TOKEN>` 即可一键解析连接。

## 回退

1. 右键退出 `AgentCapsule.exe`。
2. 在 WSL 仓库根目录运行：

```bash
/usr/bin/python3 -I -B wsl/install.py rollback
```

回退仅移除安装器新增且哈希未改动的脚本，保留用户状态目录与项目文件。
