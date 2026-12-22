# 构建与测试 PaneBeacon

[首页](../README.md)　·　[安装与回退](INSTALL.md)　·　[测试用例](../tests/)

所有命令从源码根目录运行。请保留 LF 换行，尤其是 Linux 入口。安装器对三个安装文件校验 SHA-256，修改它们后需要同步审核并更新 `wsl/install.py` 的 HASHES。仅做测试无需真实 Agent 或已配置的钩子。

## Windows

在 Windows 11 x64、.NET Framework 4.8 开发环境中运行以下 PowerShell 命令。

```powershell
.\windows\build.ps1 -Test
```

[构建脚本](../windows/build.ps1)调用本机 x64 C# 编译器生成 `windows/bin/PaneBeacon.exe`。使用 -Test 还会生成并运行 SourceTests.exe。[测试程序](../tests/SourceTests.cs)用自身子进程模拟 WSL 客户端，验证真实 Windows 参数拆分。不会调用真实发行版。配置样本和事件均为合成数据。

测试检查空配置、非法字符、缺失或重复字段、额外指令、非协议输出和非法枚举，并验证两路来源的分离。用受控时钟和延迟任务模拟切换、迟到回复、超时、离线、恢复和查询异常。只有显示状态机使用受控时间，未测真实跨系统调用时延。

## Linux / WSL

使用安装了 Python 3.9+、Bash、tmux 和常用系统工具的普通用户。请勿使用 sudo 或 Python 优化模式。

```bash
/usr/bin/python3 -I -B tests/wsl_test.py
```

[隔离测试](../tests/wsl_test.py)在临时目录内设置 HOME、TMUX_TMPDIR 和模拟工具，校验实际 socket 路径后才启动工作台。使用 --detached 创建并复用五个 tmux 窗口。通过隔离的伪终端实际附加到首页，以回车进入模拟 AGY，再按两次 Ctrl+Q 依次回首页、暂离。临时服务器仅通过测试 socket 的绝对路径关闭。测试也检查以下项目。

- Bash 和 Python 语法、干运行、重复安装、冲突与符号链接保护、修改检测和回退。
- 从 Windows 源码提取固定 Python 引导语句，配合合成用户记录验证含空格的主目录及错误用户拒绝。
- 面板开关、空事件、两个模板的命令、八个合成事件、工作区过滤、子会话过滤和落盘字段。

## 预览限制

测试覆盖源码编译、合成查询、隔离工作台及状态协议。尚未验证异机全新安装、真实 AGY/Codex 登录和钩子版本、真实 Windows 到不同发行版的端到端切换、真实终端与其他快捷键、长期驻留、多显示器和各类缩放。请在独立测试环境用非敏感项目人工确认这些项目，不要上传含对话的截图或原始日志。
