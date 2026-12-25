# Ciallo

给 Windows 版 Codex 加一条像 DeepSeek Harness 的本地用量栏。写代码时扫一眼缓存和速度，单击就能分开看最近请求、本轮和整个会话。

![Ciallo 精简栏与输入输出量](docs/strip.png)

<details>
<summary>查看展开后的用量面板（模拟数据）</summary>

![Ciallo 用量面板，展示三个统计范围](docs/details.png)

</details>

## 安装

支持 Windows 10 / 11、.NET Framework 4.8 和有本地会话记录的 Codex 桌面端。

1. [下载源码 ZIP](https://github.com/KEEL-xiaoma/ciallo/archive/refs/heads/main.zip)，解压到打算保留的目录。
2. 双击 **Install.cmd**。它会用系统自带的 C# 编译器在当前用户目录构建程序，通过 Codex CLI 安装本地插件，并启动用量栏。
3. 切回 Codex，打开一个本地对话。如果客户端提示审核插件钩子，可以先查看 [hooks.json](plugins/ciallo/hooks/hooks.json)。新安装的钩子可能需要重新打开 Codex 才会加载。

只想试用时，双击 **Start.cmd**。独立模式无需安装插件。找不到 Codex CLI 时，安装脚本也会自动进入独立模式。两种模式都不需要管理员权限、Node.js、Python、额外 API Key 或模型请求。

也可以在已有 Codex CLI 的终端里安装 GitHub 版本。

```powershell
codex plugin marketplace add KEEL-xiaoma/ciallo --ref main
codex plugin add ciallo@ciallo-local
```

## 使用

- **单击**展开明细，再点一次收起。悬停显示简短说明。**拖动**能调整位置。
- **右键**切换精简模式、跟随系统 / 浅色 / 深色、重置位置，或按时间和会话 ID 末六位固定会话。
- 绿色圆点表示正在执行，灰色表示本轮已结束。↑ 和 ↓ 是本轮输入、输出 token。右侧圆环表示上下文占用。
- 默认跟随最近活跃的本地桌面会话。并行任务可能改变最近活跃会话。只切换到历史标签页也可能没有新事件，此时请用右键固定。
- 切到其他应用时用量栏会隐藏。系统托盘的绿色 C 图标可控制显示和退出。选择退出后，双击 **Start.cmd** 可恢复。
- 双击 **Uninstall.cmd** 可退出程序、移除本插件和本地市场配置，并清理 Ciallo 的偏好及编译产物。源码目录保留。

## 这些数字怎么读

| 字段 | 计算方式 |
| --- | --- |
| 缓存命中率 | 同一范围内，缓存读取 token 总量 ÷ 输入 token 总量。按 token 加权，输入为零或缺字段时显示 — |
| 最近请求 | 最近一次有效的 `last_token_usage`。本轮第一步尚未返回时，可能属于上一轮 |
| 本轮 | 从 `task_started` 开始逐步累加，重复的累计用量只计一次。输入可能重复包含同一段上下文 |
| 整个会话 | 优先使用 Codex 上报的 `total_token_usage`。没有累计值时使用已读各步的和 |
| 上下文 | 最近请求的 token 总数 ÷ `model_context_window`，是用量估计，压缩后会变化 |
| 速度 | 可测步骤的输出 token 之和 ÷ 对应的响应区间总秒数。用助手消息或发起工具调用的时间截止，含首字等待与传输，尽量排除工具执行。它与服务端纯解码速度有差异 |
| 首 token / 本轮用时 | 采用 `task_complete` 的首字延迟和时长。执行中用本地时钟估计本轮耗时 |
| 推理、缓存写入、额度 | 只显示服务提供方上报的值。推理 token 单列展示，不重复加进输出。额度可用时在面板底部显示 |

数据随本地 `token_count` 事件刷新。部分中转或自定义模型不会上报所有字段。缺失值显示 —，明确上报的零会显示 0。费用取决于供应商和模型，插件不推算账单。

## 工作方式与隐私

这是一个 [Codex 插件](https://developers.openai.com/codex/plugins/build/)和一个原生 Windows 小窗口。用量栏浮在前台 Codex 窗口底部，尝试根据系统提供的编辑框边界对齐。获取不到边界时使用底部居中位置，可手动拖动。它不会改写客户端文件、向网页注入脚本、开启调试端口或代理模型请求。

- 插件通过 [UserPromptSubmit](https://developers.openai.com/codex/hooks/) 启动本机程序。钩子收到标准输入后只提取合法的会话 UUID，不把提示词传给用量栏。启动脚本不向对话追加文本。
- 程序只读扫描 `%CODEX_HOME%\sessions`，未设置时使用 `%USERPROFILE%\.codex\sessions`。会话文件本身含有聊天内容。解析器按行筛选会话元数据、时间和用量，不复制会话或写出正文。
- 程序仅在 `%LOCALAPPDATA%\Ciallo` 下保留编译产物、最近提示的会话 UUID、布局偏好和退出标记。插件运行期间不发起网络请求，不设置开机自启。
- 桌面客户端名称、辅助功能树或 JSONL 格式的更新可能影响定位和统计。远程云端任务、浏览器版 ChatGPT 和普通 CLI 会话不在默认范围内。

## 开发和验证

在 Windows PowerShell 或 PowerShell 7 中，从仓库根目录运行测试。

```powershell
.\tests\test.cmd
```

测试使用虚构数据，覆盖缓存加权、缺失值、重复事件、轮次边界、长行、分段写入、文件截断和多种 DPI 布局。构建和测试结果位于被 Git 忽略的 `.build`。本仓库预览来自同一渲染器的测试样例。

[MIT License](LICENSE) · 独立社区项目，与 OpenAI、DeepSeek 无隶属关系。
