# 参与贡献

感谢关注 `DshTaskProgressOverlay`。提交 Issue 或 PR 前请阅读本文件与 [SECURITY.md](SECURITY.md)。

## 本地环境

- Windows 10/11
- Node.js 24（测试只使用内置 `node:test`，无需安装 npm 依赖）
- .NET Framework 4.x（构建使用系统 `csc.exe`，无 NuGet 依赖）

## 本地验证

在仓库根目录执行：

```powershell
node --test tests/task-progress.test.mjs
powershell -NoProfile -ExecutionPolicy Bypass -File .\overlay\build.ps1
```

测试只使用合成会话和临时目录，不会读取真实 DSH 数据，也不会启动悬浮条 EXE。请在提交前运行测试；改动 C# 时也请运行构建。不要把编译后的 EXE 或测试日志加入提交。

## 报告问题

- 使用仓库的 Issue 模板，说明复现步骤、期望结果、实际结果、DSH 版本与 Windows 版本。
- 不要附上真实会话标题、会话 ID、用户名、本机路径、访问令牌、原始日志或含敏感信息的截图。
- **安全漏洞不要在公开 Issue 中披露**，请按 [SECURITY.md](SECURITY.md) 的私密渠道报告。

## 提交改动

- 一个 PR 尽量只解决一个清晰的问题，并说明关联的 Issue 或复现方式。
- 行为变化请补充或更新 `tests/task-progress.test.mjs` 中的合成数据测试。
- 保持现有代码风格与文档一致，不提交个人路径、运行日志或其他未脱敏材料。
- 新增运行时或工具依赖前请先开 Issue 讨论；本项目目前刻意保持零 npm/NuGet 依赖。
- 提交即表示你同意将贡献按本仓库的 [MIT License](LICENSE) 授权。

维护者可能无法保证固定响应时间。
