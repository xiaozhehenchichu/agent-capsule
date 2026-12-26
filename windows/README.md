# Windows 桌面胶囊

| 文件 | 用途 |
| --- | --- |
| [source.conf.example](source.conf.example) | 空白来源配置模板（`distribution=`、`user=`） |
| [Source.cs](Source.cs) | 严格来源校验、防冷启 WSL 通信、协议解析、账本/偏好持久化与 JSON 辅助 |
| [Capsule.cs](Capsule.cs) | 零弹窗 WinForms 界面、动态 6 态系统托盘图标、Win11 DWM 圆角、选项点选与简短回复栏 |
| [generate_icon.py](generate_icon.py) | 纯 Python stdlib 多分辨率 `.ico` 生成器 |
| [agent-capsule.ico](agent-capsule.ico) | 6 档尺寸应用图标（16/24/32/48/64 DIB + 256 PNG） |
| [build.ps1](build.ps1) | Windows x64 编译脚本（`/warnaserror+` + `/win32icon`），`-Test` 运行单元测试 |

[构建与连接](../docs/INSTALL.md#windows) · [安全与隐私](../SECURITY.md) · [返回首页](../README.md)
