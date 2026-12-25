# 第三方组件与许可说明

> 本说明基于 2026-12-25 审阅时的源文件与本地环境，不构成法律意见，也不替代正式发行时各组件附带的许可证全文。

## 项目自身许可

根级 [LICENSE](LICENSE) 采用 MIT License，版权署名为 `Copyright (c) 2026 231g-sudo`。`packages/dsh-task-progress/package.json` 同步声明 `"license": "MIT"`；`private: true` 仅保留防止意外发布到 npm 的包元数据设置，不妨碍源码按 MIT 发布。

MIT 适用于本项目原创的插件代码、WPF 悬浮条源码、构建脚本、测试、说明与图标；不覆盖 DeepSeek Harness、Microsoft .NET、Windows 或其他第三方组件的权利。项目所有者应能确认所贡献代码与图标均为本人原创或有权按 MIT 授权。

## 运行时和构建组件

| 组件 | 用途 | 仓库内是否包含 | 许可/分发提示 |
| --- | --- | --- | --- |
| DeepSeek Harness Host 插件 API | 加载插件、提供会话与标题服务 | 否 | 属于宿主软件；按其自身许可及预发布 API 规则使用，本项目非官方 |
| Node.js 内置模块 `crypto`/`net`/`child_process`/`fs`/`path`/`url` 及测试框架 `node:test` | 随机管道名、本机通信、子进程、日志、路径与测试 | 否 | Node.js 由宿主/本地运行时提供，遵循其各自许可 |
| Microsoft .NET Framework 4.x / WPF / WinForms / JavaScriptSerializer | 编译并运行 C# 悬浮条 | 否；仅源码调用 | 系统框架组件由 Windows/.NET 提供；若重新分发框架或组件须遵循 Microsoft 条款 |
| Windows `user32.dll` API | 置顶、点击穿透与 DPI 感知 | 否 | 操作系统接口，仅本机调用 |
| 项目 `icon.svg` | 插件图标 | 是，MIT | 项目原创发布资产；如所有者实际使用了第三方素材则应替换或另行声明 |

## npm 依赖状态

`package.json` 未声明 dependencies、devDependencies、optionalDependencies 或 peerDependencies，因此当前没有需要锁定的第三方 npm 包，也没有 `package-lock.json`。自动化测试使用 Node 内置测试框架，悬浮条由系统 `csc.exe` 直接编译单个 C# 文件，不使用 NuGet。若以后加入外部依赖，应先补充确切版本锁定、许可证与漏洞检查。

## 发布提示

- 编译出的 EXE 被 `.gitignore` 排除；发布二进制 Release 时应附对应源码版本、MIT/LICENSE、本声明、校验和及自身安全测试结果，并重新核对框架与图标等第三方义务。
- 本仓库不含原始运行日志、截图、用户数据或真实测试素材。不要为了示例而重新加入包含会话标题、ID 或个人路径的文件。
- 本次未执行在线 npm/OSV 漏洞库查询；零外部依赖不等于宿主或系统组件不存在漏洞。
