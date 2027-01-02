# AgentCapsule

**WSL AI Agent 按需工作台 + Windows 零打扰桌面胶囊**  
*On-demand WSL tmux workbench & zero-popup Windows desktop dock for CLI AI agents — smoked-titanium Bento UI, 3 themes, interactive token analytics, and safe quick-choice replies.*

![AgentCapsule 本地状态流](docs/assets/status-flow.svg)

[安装工作台](docs/INSTALL.md#wsl)　·　[连接 Windows](docs/INSTALL.md#windows)　·　[运行测试](tests/)　·　[安全与隐私](SECURITY.md)

## 核心能力

1. **按需工作台（`agent-capsule`）**  
   启动或重连默认只打开 `Code`、`Tokens`、`Processes`、`Home`，**绝不后台强拉 `AGY` 或 `Codex`**；在 `Home` 中按 `Enter`、`1-6` 直达或 `n` / `Ctrl+n` 才按需启动。内置 `escape-time 10ms` 防卡顿调优（消除 `Esc`/`Alt+[` 默认 500ms 延迟）、`status-interval 5s` 节流、`p` 键单项目隔离工作台切换、`m` 键手机远程管理、`Ctrl+q` 三层返回（对话 → 会话列表 → 首页 → 暂离）与宽屏防抖实时预览（`↑`/`↓`，`Ctrl+b P` 开关，大对话退回等待上限 `1.2s`）。针对 AGY 自动审批器仅盯着前台会话流的机制，内置 **运行中自动预览防断流保护**（右侧会话处于 `Working` / `Needs you` 或流式输出/待审批时跳过自动预览，避免误切导致后台挂起）以及 **多独立 AGY 保活窗格**（`AGY`、`AGY-2`..`AGY-6`；首页按 `a` 或任意窗格按 `Ctrl+b A` 一键新开，按 `w` 查看并跳转全部保活窗格）。
2. **Smoked Titanium Bento 桌面胶囊（`AgentCapsule.exe`）**  
   单文件 WinForms 悬浮坞，内置全新 **胶囊透镜几何 `.ico` 图标** 与 6 态动态托盘徽章、**三套原生主题**（`曜石钛金` / `瓷白磨砂` / `深海极光`，自动联动 Win11 DWM 深浅边框并持久化）。紧凑态与 Win11 圆角同心，含顶部实时微光条与今日 Token 快捷芯片；展开态采用 **2 列 Bento 卡片**、**统一 Spotlight 回复坞**、**纵向时间线** 与 **零分配字体缓存 + 自适应轮询**。**零弹窗、零气泡**，统一展示 `执行中` / `已完成` / `等待中` / `待选择` / `已中断` / `异常`。
3. **实时 Token 记账与交互趋势（`agent-capsule-tokens`）**  
   AGY 抗压缩累计统计、Codex 只读 SQLite 历史回填与 MCP 零重复升级、`Tokens` 交互窗格（含文件指纹缓存与 `15s` SQLite 节流）、`--tmux-status` 快速缓存通道、`token-daily.tsv` 每日归档，以及 Windows 端 **Input/Output/Cache 三段构成条**、**悬停查看每日明细的交互式 7 日堆叠柱状图**。
4. **安全快捷点选与简短回复**  
   仅在内存中识别终端底部交互菜单（严格过滤普通正文与会话目录列表），支持展开面板点击或 `1-6` 快捷键发送（高危权限 / 信任 / 删除 / 命令项需 **5 秒内二次点击确认**，并附实时倒计时进度条），以及内嵌中文输入栏发送简短回复。
5. **Android 手机端远程控制与原生小应用 APK（`agent-capsule-mobile` + `android/`）**  
   纯 Python 标准库零依赖 PWA 控制台（默认监听 `127.0.0.1:8765`），并提供纯 Android SDK 原生轻量 APK（**`com.agentcapsule.mobile`，零 Gradle/AndroidX 臃肿依赖，仅申请网络权限**）。支持实时监控 AGY/Codex 状态与并发会话、二次确认远程点选、简短指令发送、实时终端画面与方向键/返回/新会话遥控、Token 趋势与净耗/缓存命中率、单项目工作台切换，原生客户端额外支持一键粘贴配对链接、USB/LAN 自动探测切换、暗色无白屏启动与硬件返回键平滑退回。
   - 256 位随机密钥（`mobile.key`，`0600` 权限）、恒定时间校验、`HttpOnly; SameSite=Strict` 签名 Cookie、防爆破限速（8 次失败 / 60 秒返回 `429`），且**仅开放白名单操作，拒绝任意 Shell 执行**。
   - 安装包可直接从 [GitHub Releases](https://github.com/xiaozhehenchichu/agent-capsule/releases) 下载 `AgentCapsule.apk`，或本地运行 `/usr/bin/python3 android/build.py build` 一键编译签名。
   - 三种接入方式：① **Wi-Fi 局域网**：右键 Windows 托盘开启「手机远程中继 (LAN :8766)」或运行 `windows/mobile-bridge.ps1`；② **USB 直连**：`adb reverse tcp:8765 tcp:8765` 后 App 自动探测 `127.0.0.1:8765`（或运行 `android/build.py adb-test` 一键安装配对）；③ **异地组网**：经 Tailscale/ZeroTier 等加密内网访问。

## 快速开始

### 1. WSL 端

```bash
/usr/bin/python3 -I -B wsl/install.py check     # 仅检查冲突，不写入
/usr/bin/python3 -I -B wsl/install.py install   # 安装 6 个脚本并记录 SHA-256
```

完成后运行 `agent-capsule` 进入按需工作台，或 `agent-capsule --tokens` 查看实时 Token 统计；启动手机端远程服务可执行 `agent-capsule --mobile start`（或在 Home 界面按 `m` 管理与轮换密钥）。环境变量（如 `AGENT_CAPSULE_EAGER_AGENTS=0`、`AGENT_CAPSULE_AUTO_PREVIEW=1`）详见 [安装指南](docs/INSTALL.md)。

### 2. Windows 端

```powershell
.\windows\build.ps1 -Test
```

将 `windows\source.conf.example` 复制为 `windows\bin\source.conf`，填入目标 WSL 发行版与非 `root` Linux 用户名，双击运行 `windows\bin\AgentCapsule.exe` 即可。

## 目录结构

| 目录 | 说明 | 核心入口 |
| --- | --- | --- |
| [`docs/`](docs/) | 安装、配置、回退与测试说明 | [安装指南](docs/INSTALL.md) · [测试指南](docs/TESTING.md) |
| [`wsl/`](wsl/) | tmux 工作台、Token 记账器、手机 PWA 与桥接脚本 | [agent-capsule](wsl/files/bin/agent-capsule) · [agent-capsule-tokens](wsl/files/bin/agent-capsule-tokens) · [agent-capsule-mobile](wsl/files/bin/agent-capsule-mobile) · [home.py](wsl/files/lib/agent-capsule/home.py) · [status.py](wsl/files/lib/agent-capsule/status.py) · [bridge.py](wsl/files/lib/agent-capsule/bridge.py) |
| [`windows/`](windows/) | Windows 悬浮胶囊源码、LAN 中继与构建脚本 | [Source.cs](windows/Source.cs) · [Capsule.cs](windows/Capsule.cs) · [mobile-bridge.ps1](windows/mobile-bridge.ps1) · [generate_icon.py](windows/generate_icon.py) · [build.ps1](windows/build.ps1) |
| [`android/`](android/) | 原生 Android 轻量客户端与零 Gradle 构建脚本 | [MainActivity.java](android/app/src/main/java/com/agentcapsule/mobile/MainActivity.java) · [AndroidManifest.xml](android/app/src/main/AndroidManifest.xml) · [build.py](android/build.py) |
| [`tests/`](tests/) | 隔离测试套件（WSL + Windows） | [wsl_test.py](tests/wsl_test.py) · [SourceTests.cs](tests/SourceTests.cs) |

## 安全与隐私

- 仓库**不含**任何个人配置、用户名、发行版名、会话记录、截图或编译产物。
- Windows 端仅通过 EXE 旁本地 `source.conf` 指定目标 WSL 发行版与非 `root` 用户；未配置或目标发行版离线时**绝不冷启动 WSL**。
- 状态文件仅保存 `{boot, state, ts}`（自动清理 30 天以上陈旧条目），Token 账本仅记录数值计数；终端待选菜单仅在内存中解析，不落盘对话正文。
- 详见 [SECURITY.md](SECURITY.md) 与 [MIT 许可证](LICENSE)。
