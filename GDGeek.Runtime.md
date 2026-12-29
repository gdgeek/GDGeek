# GDGeek.Runtime

提供独立的 Unity 开发基础能力，包括任务、状态机、序列化、动画和组件工具。

## 主要代码

- [Singleton.cs](Plugins/GDGeek/Utils/Singleton.cs)
- [Task.cs](Plugins/GDGeek/Running/Task/Task.cs)
- [TaskList.cs](Plugins/GDGeek/Running/Task/TaskList.cs)
- [StateMachine.cs](Plugins/GDGeek/State/Chart/State/StateMachine.cs)
- [StateMachine.cs](Plugins/GDGeek/State/StatechartDiagram/StateMachine.cs)
- [TweenPosition.cs](Plugins/GDGeek/Tweener/Transform/TweenPosition.cs)

以上列出 6 个入口。当前编辑器编译范围为 175 份源码。任务、状态机和 [FileData](Plugins/GDGeek/File.Data.cs) 保留在核心程序集中，原有命名空间不变。

## 功能依赖

- 使用网络下载、文件缓存、纹理或音频管理器的功能显式引用 [GDGeek.Downloads](Plugins/GDGeek/FileDownload/GDGeek.Downloads.asmdef)，共 16 份源码。
- 体素解析、构建与示例组件归入 [GDGeek.Voxel](Plugins/Voxel/GDGeek.Voxel.asmdef)，共 42 份源码。体素导入器仍属于 GDGeek.Editor。
- 两个功能程序集单向引用 GDGeek.Runtime。修改其中一项实现时，任务和状态机无需为此重新编译。按程序集全名反射查找下载或体素实现的外部工具需使用新程序集名。

## 编译范围

- 当前验证的编译配置为 `Editor`、`Player`。
- [程序集定义](GDGeek.Runtime.asmdef)
