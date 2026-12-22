# Windows 状态灯

胶囊显示 AGY 和 Codex 的最近状态。单击展开可看面板开关和事件时间，右键可切换置顶、复位或退出。退出状态灯不会关闭 WSL 会话。

| 文件 | 用途 |
| --- | --- |
| [source.conf.example](source.conf.example) | 空白配置模板，填写目标发行版和 Linux 用户名 |
| [Source.cs](Source.cs) | 校验来源、读取快照并丢弃切换来源前的迟到结果 |
| [Capsule.cs](Capsule.cs) | 把事件映射为中文提示，绘制胶囊并处理鼠标操作 |
| [build.ps1](build.ps1) | 编译 Windows x64 程序，传入 `-Test` 可运行来源测试 |

配置文件 `source.conf` 应放在 EXE 旁，只保存在本机。收到「已回复」后，请回到 WSL 验证实际结果。

[构建与连接](../docs/INSTALL.md#windows) · [安全与隐私](../SECURITY.md) · [项目首页](../README.md)
