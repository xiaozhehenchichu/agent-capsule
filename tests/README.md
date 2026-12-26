# 隔离测试

两套测试均使用模拟数据，无需登录真实 Agent 或触碰现有会话。

| 测试 | 覆盖内容 | 运行命令 |
| --- | --- | --- |
| [SourceTests.cs](SourceTests.cs) | 配置校验、离线防冷启、协议解析、零弹窗/禁用词检查、账本/偏好、状态跃迁、JSON 转义与托盘图标 | `.\windows\build.ps1 -Test` |
| [wsl_test.py](wsl_test.py) | 引导提取校验、安装/回退、按需启动、钩子/防误判、tmux 点选与中文回复、Token 桥接同步 | `/usr/bin/python3 -I -B tests/wsl_test.py` |

[测试指南](../docs/TESTING.md) · [返回首页](../README.md)
