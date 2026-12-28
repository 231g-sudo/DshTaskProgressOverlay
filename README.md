# DSH 全局任务进度悬浮条

[![CI](https://github.com/231g-sudo/DshTaskProgressOverlay/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/231g-sudo/DshTaskProgressOverlay/actions/workflows/ci.yml)

> **非官方声明**：本项目是独立第三方开源插件，与 DeepSeek / DeepSeek Harness 官方不存在隶属、赞助、代理或背书关系。“DeepSeek Harness / DSH”等名称仅用于说明兼容对象，相关商标归其权利人所有。

DeepSeek Harness（DSH）的 Windows 本地插件：在桌面最上层显示会话进度卡片，汇总每个会话的标题、运行/等待/完成/失败状态、当前工具、耗时、turn、todo 完成度、子代理和后台任务计数。DSH 运行时自动显示，退出后自动消失。

> **仓库范围**：仅保留插件、WPF 悬浮条源码、构建/开发脚本、自动化测试、图标、文案和说明。不包含编译后的 EXE、运行状态、日志、测试截图、个人路径配置或原机器上的其他文件。

## 目录结构

```text
packages/dsh-task-progress/
  index.js                 DSH Node 插件：事件汇总、最小化快照、本机命名管道与子进程
  package.json             本地插件包元数据（无外部 npm 依赖）
  cordis.patch.yml         脱敏后的插件插入配置，默认关闭插件日志文件
  icon.svg                 矢量图标
  locale/                  中英文元数据
  docs/DETAIL.md           状态、轮播、交互和限制说明
overlay/
  TaskProgressOverlay.cs   C# / WPF 置顶卡片、托盘与位置持久化
  build.ps1                使用系统 .NET Framework 编译器构建
scripts/dev.ps1            本地构建、重启和查看日志的开发辅助脚本
tests/task-progress.test.mjs  使用合成数据的 Node 自动化测试
.github/                   CI 工作流、Issue 与 PR 模板
CONTRIBUTING.md            贡献指南
CHANGELOG.md               版本更新记录
LICENSE                    MIT License
```

## 构建与验证

环境：Windows 10/11，带 .NET Framework 4.x 的系统；运行插件需要兼容的 DSH Host，本仓库不包含 DSH 本体。项目不引入 NuGet 包，也不依赖第三方 npm 包。Node 测试使用内置 `node:test`，本次在 Node.js v24.21.0 验证。

在仓库根目录执行：

```powershell
node --test tests/task-progress.test.mjs
powershell -NoProfile -ExecutionPolicy Bypass -File .\overlay\build.ps1
```

测试在操作系统临时目录创建合成会话与日志，并启动仅用于测试的随机命名管道；不读取真实 DSH 数据、不启动悬浮条 EXE。测试覆盖默认日志脱敏、显式诊断开关，以及本机管道只发送渲染所需字段并汇总状态、todo、子代理、后台任务和审批。测试不替代真实 DSH 版本的端到端兼容验证。

构建脚本从系统目录查找 `csc.exe`，输出 `packages/dsh-task-progress/overlay/TaskProgressOverlay.exe`。生成的 EXE 是可重建产物，已被忽略，不随源码提交。`scripts/dev.ps1 -Build` 也会构建，但会先强制结束名为 `TaskProgressOverlay` 的进程；`-Restart`、`-Tail` 属于本机开发辅助，不是生产安装步骤。

将 `packages/dsh-task-progress` 作为本地 DSH 插件装载的方式取决于你的 DSH 版本与本地配置，本仓库不自动修改全局配置。`cordis.patch.yml` 只保留 `autoLaunch: true`；排障时可自行添加未入库的本地 `logFile`。默认日志不含会话标题、ID 或错误原文，只有显式设置 `logSensitive: true` 才记录详细信息，仍请勿公开日志。

## 使用与限制

完整功能、轮播、审批等待、已读判定和局限见 [docs/DETAIL.md](packages/dsh-task-progress/docs/DETAIL.md)。仅支持 Windows；窗口置顶依赖桌面合成，独占全屏程序上可能不可见。插件 API 属于预发布接口，DSH 升级后可能需要适配；本项目不是 DeepSeek 官方插件。

## 隐私与安全

悬浮条只在本机运行：Node 插件默认每次加载生成本次随机的命名管道名，通过 `\\.\pipe\dsh-progress-<pid>-<随机后缀>` 把最小化进度 JSON 发给本机悬浮条进程；没有 HTTP 上传、遥测、自动更新或截图读取。管道无应用层认证或加密，只应视为同机本机通信，详见 [PRIVACY.md](PRIVACY.md) 与 [SECURITY.md](SECURITY.md)。

## 参与贡献

欢迎提交 Issue 与 PR。开发环境、测试命令和提交要求见 [CONTRIBUTING.md](CONTRIBUTING.md)，版本记录见 [CHANGELOG.md](CHANGELOG.md)，问题模板在 [.github/ISSUE_TEMPLATE](.github/ISSUE_TEMPLATE/)。

## 许可证

项目原创代码、脚本、测试、文档与图标以 [MIT License](LICENSE) 发布。第三方宿主、运行时、操作系统组件不在本许可证覆盖范围，见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
