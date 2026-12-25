# DSH 全局任务进度悬浮条

DeepSeek Harness（DSH）的 Windows 本地插件：在桌面最上层显示会话进度卡片，汇总每个会话的标题、运行/等待/完成/失败状态、当前工具、耗时、turn、todo 完成度、子代理和后台任务计数。DSH 运行时自动显示，退出后自动消失。

> **仓库范围**：私有源码审阅快照。仅保留插件、WPF 悬浮条源码、构建/开发脚本、图标、文案和说明。不包含编译后的 EXE、运行状态、日志、测试截图、个人路径配置或原机器上的其他文件。

## 目录结构

```text
packages/dsh-task-progress/
  index.js                 DSH Node 插件：会话事件汇总、本机命名管道与悬浮条子进程
  package.json             本地插件包元数据（无外部 npm 依赖）
  cordis.patch.yml         脱敏后的插件插入配置，默认关闭插件日志文件
  icon.svg                 矢量图标
  locale/                  中英文元数据
  docs/DETAIL.md           状态、轮播、交互和限制说明
overlay/
  TaskProgressOverlay.cs   C# / WPF 置顶卡片、托盘与位置持久化
  build.ps1                使用系统 .NET Framework 编译器构建
scripts/dev.ps1            本地构建、重启和查看日志的开发辅助脚本
```

## 构建悬浮条

环境：Windows 10/11，带 .NET Framework 4.x 的系统。项目不引入 NuGet 包，也不依赖第三方 npm 包。插件由兼容的 DSH Host 加载，本仓库不包含 DSH 本体。

在仓库根目录执行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\overlay\build.ps1
```

脚本从系统目录查找 `csc.exe`，输出 `packages/dsh-task-progress/overlay/TaskProgressOverlay.exe`。生成的 EXE 是可重建产物，已被忽略，未随仓库上传。`scripts/dev.ps1 -Build` 也会构建，但会先强制结束名为 `TaskProgressOverlay` 的进程；`-Restart`、`-Tail` 属于本机开发辅助，不是生产安装步骤。

将 `packages/dsh-task-progress` 作为本地 DSH 插件装载的方式取决于你的 DSH 版本与本地配置，本仓库不自动修改全局配置。`cordis.patch.yml` 只保留 `autoLaunch: true`；如排障时自行添加 `logFile`，请使用未入库的本地路径，并勿提交或转发日志。

## 使用与限制

完整功能、轮播、审批等待、已读判定和局限见 [docs/DETAIL.md](packages/dsh-task-progress/docs/DETAIL.md)。仅支持 Windows；窗口置顶依赖桌面合成，独占全屏程序上可能不可见。插件 API 属于预发布接口，DSH 升级后可能需要适配。

## 隐私摘要

悬浮条只在本机运行，通过命名管道 `\\.\pipe\dsh-progress-v1` 把进度 JSON 发给本机悬浮条进程；没有 HTTP 上传、遥测、自动更新或截图读取。插件会读取会话标题、工具名、状态计数及审批/提问信息，详情和日志隐私边界见 [PRIVACY.md](PRIVACY.md)。漏洞报告见 [SECURITY.md](SECURITY.md)。

## 许可证状态

原始项目目录未发现根级许可证，本快照继续保持私有，不擅自追加 MIT 或其他许可。第三方组件边界见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
