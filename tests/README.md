# 隔离测试

两套测试都使用模拟数据，无需登录真实 Agent。在仓库根目录运行对应命令。

| 环境 | 测试内容 | 运行命令 |
| --- | --- | --- |
| [Windows](SourceTests.cs) | 配置校验、切换来源、超时、迟到结果和恢复 | `.\windows\build.ps1 -Test` |
| [WSL](wsl_test.py) | 隔离安装、会话复用、按键操作、事件转换和回退 | `/usr/bin/python3 -I -B tests/wsl_test.py` |

WSL 测试用临时 HOME 和独立 tmux 套接字。Windows 测试用子进程模拟查询，真实跨发行版联动仍需单独验证。

[测试前提与覆盖范围](../docs/TESTING.md) · [项目首页](../README.md)
