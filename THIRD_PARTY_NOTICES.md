# 第三方组件与许可说明

> 本说明基于 2026-12-25 审阅时的项目源文件与本地环境。不构成法律意见，也不替代正式发行时各组件附带的许可证全文。

## 项目自身许可

原始项目没有根级 LICENSE，`packages/dsh-task-progress/package.json` 标记 `private: true`。本仓库继续保持私有，未自动选择 MIT、Apache-2.0 或其他开源许可证。公开或分发前需由项目所有者确定自身许可。

## 运行时和构建组件

| 组件 | 用途 | 仓库内是否包含 | 许可/分发提示 |
| --- | --- | --- | --- |
| DeepSeek Harness Host 插件 API | 加载插件、提供会话与标题服务 | 否 | 属于宿主软件；按其自身许可及预发布 API 规则使用 |
| Node.js 内置模块 `net`/`child_process`/`fs`/`path`/`url` | 本机管道、子进程、日志与路径 | 否 | Node.js 及其内置模块由宿主/本地运行时提供，遵循其各自许可 |
| Microsoft .NET Framework 4.x / WPF / WinForms / JavaScriptSerializer | 编译并运行 C# 悬浮条 | 否；仅源码调用 | 系统框架组件由 Windows/.NET 提供；若重新分发框架或组件须遵循 Microsoft 条款 |
| Windows `user32.dll` API | 置顶、点击穿透与 DPI 感知 | 否 | 操作系统接口，仅本机调用 |
| 项目 `icon.svg` | 插件图标 | 是 | 原始项目内原创资产；未发现额外第三方来源声明，公开前所有者确认版权 |

## npm 依赖状态

`package.json` 未声明 dependencies、devDependencies、optionalDependencies 或 peerDependencies，因此当前没有需要锁定的第三方 npm 包，也没有 `package-lock.json`。悬浮条由系统 `csc.exe` 直接编译单个 C# 文件，不使用 NuGet。若以后加入外部包或脚本，应先补充确切版本锁定、许可证与漏洞检查。

## 发布前提示

- 编译出的 EXE 被 `.gitignore` 排除，不在此私有源码仓库中；发布发行包时应单独评估框架、图标与第三方声明，并验证二进制内容。
- 本仓库不含原始运行日志、截图、用户数据或测试素材。不要为了“保留示例”而把包含真实会话标题的日志/截图重新加入。
- 本次未执行在线 npm/OSV 漏洞库查询；零外部依赖不等于宿主或系统组件不存在漏洞。
