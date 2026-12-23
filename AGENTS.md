# AGENTS.md

本文件供在本仓库工作的代码代理使用。开始改动前先读 [开发文档入口](docs/dev/README.md) 和 [架构总览](docs/dev/architecture.md)；任务涉及具体功能时再读对应子系统文档。

## 常用验证

- 日常 Debug 构建：`build-jit.bat`。
- Native AOT 发布构建：`build-aot.bat`。
- 纯逻辑自检：构建产物 `OSTGUI.exe --trainer-selftest`，退出码必须为 0。
- 文档检查：`powershell -ExecutionPolicy Bypass -File tools\doc-check.ps1`。

具体说明和手工验证范围见 [开发与验证](docs/dev/testing.md)。

## 修改原则

- 以源码、测试和实际运行结果为准。未实际验证的效果或环境限制，在说明中明确标为未验证，不能写成已确定结论。
- 新增或修改纯逻辑时同步补自检，并先确认错误断言会失败再改回。
- 改动了稳定行为、入口、配置或边界时同步更新对应子系统文档；不把调试流水、临时数字和行号写进参考文档。
- 文档跟随仓库实际状态维护，旧实现被替代后改正文或删除；不要另加一份平行说明。
- 保持用户可见文字与日志的书面表达，失败不得静默吞掉。
