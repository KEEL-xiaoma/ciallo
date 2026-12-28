# Ciallo 1.1.2

**在 Codex 里看当前对话用了多少，在 CC Switch 里看 Lacanien 还剩多少。**

Ciallo 是一条跟随 Windows 版 Codex 的本地用量栏。单击展开，右上角就是对话名。可以对比最近请求、本轮和整个会话的缓存命中、速度与 token 用量。需要录屏时，右键隐藏名称。

**[下载 Windows 源码 ZIP](https://github.com/KEEL-xiaoma/ciallo/archive/refs/heads/main.zip)**　·　[第一次使用](00-先读我.txt)　·　[余额助手](extras/cc-switch-usage/README.md)　·　[用量怎么算](#这些数字怎么读)

下载后点「全部解压」。试用用量条双击 **Start.cmd**，只查 Lacanien 余额双击 **CC-Switch.cmd**。两个入口独立，可以只用一个。

![左侧为当前对话，中间为固定的长标题，右侧为隐藏名称的效果](docs/title-preview.png)

*左侧跟随当前对话，中间固定长标题，右侧隐藏名称。图中都是模拟数据。面板不展示对话编号。*

## 选你需要的功能

建议先试用。想随 Codex 对话启动，再把解压目录放到打算长期保留的地方。

| 想做什么 | 打开哪个文件 | 运行条件 |
| --- | --- | --- |
| 先试用 Codex 用量条 | [Start.cmd](Start.cmd) | Windows 10 / 11，.NET Framework 4.8。首次会在本机编译，不注册插件 |
| 让用量条随本地 Codex 对话启动 | [Install.cmd](Install.cmd) | 有 Codex CLI 时安装本地插件，否则启动独立模式 |
| 在 CC Switch 里看 Lacanien 余额 | [CC-Switch.cmd](CC-Switch.cmd) → 自动只读检查 → 按 2 再按 Y | 已配置 CC Switch。源码版批量工具需要 Node.js 22.13+，Windows x64 试用包自带运行时 |

用量条不需要 API 密钥，也不会发起联网请求。安装用量条不会修改 CC Switch，安装余额脚本也不会启动悬浮窗。只想处理一张卡片，可以按[单卡说明](extras/cc-switch-usage/README.md#只用单条脚本)直接粘贴公开脚本，无需 Node.js。

## 用量条

**单击**展开或收起，**拖动**调整位置，**右键**选择会话、外观、精简模式或隐藏会话名称。绿色圆点表示正在执行，灰色表示本轮结束。↑ 和 ↓ 显示本轮输入和输出，右侧圆环显示上下文占用。

默认跟随当前对话。切换时先清空旧数字，等新会话写入用量。其他会话在后台运行时不会抢走显示目标。系统关闭动画效果时使用静态图标。

![切换对话后，旧数据清空，星轨出现，新数据就绪](docs/switch.gif)

### 同时打开多个会话

展开后，左侧显示「当前对话」或「固定对话」，右上角显示对话名。长标题按可用宽度省略。鼠标悬停在标题上可查看更长的名字和编号末六位。右键菜单保留名称、时间和短编号，两个同名会话也能区分。改名后无需再发消息，索引刷新时会同步。录屏前勾选「隐藏会话名称」，菜单、详情和悬停提示会一起隐藏名称。

| 按名称固定 | 隐藏会话名称 |
| --- | --- |
| ![示例菜单，两个同名会话有不同的短 ID](docs/menu.png) | ![示例菜单，仅显示时间与短 ID](docs/menu-private.png) |

*图中为相关菜单项的离屏渲染，所有名称和数字均为测试样例。*

- 自动跟随取决于桌面端保存当前导航状态的时间。多窗口可能共用同一条记录。无法识别时可右键固定会话，再选「跟随当前对话」恢复。
- 切到其他应用时用量栏会隐藏。托盘绿色 C 图标可控制显示和退出。
- 运行 `Uninstall.cmd` 可停用用量栏并暂停钩子，保留插件文件、偏好和历史记录。运行 `Start.cmd` 恢复。要取消插件注册，可在 Codex 的插件管理界面操作。

### 安装与升级

试用时双击 `Start.cmd`。它使用 Windows 自带的 C# 编译器，在 `%LOCALAPPDATA%\Ciallo` 下生成当前用户的 `Ciallo-1.1.2.exe`，与旧版分开保存。手动启动会重新启动用量条，保留已有布局。退出和恢复都无需重启 Codex。

要随对话启动，运行 `Install.cmd`。若客户端提示审核插件钩子，请核对 [hooks.json](plugins/ciallo/hooks/hooks.json)。新钩子可能需要重新打开 Codex 才会加载。

也可以在已有 Codex CLI 的终端里安装 GitHub 版本。

```powershell
codex plugin marketplace add KEEL-xiaoma/ciallo --ref main
codex plugin add ciallo@ciallo-local
```

## CC Switch 的 Lacanien 余额

`CC-Switch.cmd` 先显示离线汇总。按 1 查看含供应商名称的明细。按 2 再按 Y 会为已有配置补上缺失脚本，修复已知通用模板的 404，并在当前数据库加入三条可停用的 SQLite 触发器。之后新增或改址的匹配配置会自动处理。它按实际 HTTPS API 地址匹配，保留站点自带脚本、手写脚本、明确停用的查询和原有刷新间隔。

回到 CC Switch，打开对应应用的供应商列表，点击卡片上的余额可刷新。查询由 CC Switch 使用各自已保存的密钥发往 `https://lacanien.com/v1/usage`。无需新建密钥、代理、开机任务或常驻服务。只想处理一次可选 3。选 4 可检查授权是否有效，只显示结果和数量。需要了解备份、回滚、适配范围及 401 的处理方式，请读[配套工具说明](extras/cc-switch-usage/README.md)。

## 这些数字怎么读

| 字段 | 计算方式 |
| --- | --- |
| 缓存命中率 | 同一范围内，缓存读取 token 总量 ÷ 输入 token 总量。按 token 加权，输入为零或缺字段时显示 — |
| 最近请求 | 本轮最近一次有效的 `last_token_usage`。本轮第一步尚未返回时显示等待状态 |
| 本轮 | 从 `task_started` 开始逐步累加，重复的累计用量只计一次。输入可能重复包含同一段上下文 |
| 整个会话 | 优先使用 Codex 上报的 `total_token_usage`。没有累计值时使用已读各步的和 |
| 上下文 | 最近请求的 token 总数 ÷ `model_context_window`，是用量估计，压缩后会变化 |
| 速度 | 可测步骤的输出 token 之和 ÷ 对应的响应区间总秒数。用助手消息或发起工具调用的时间截止，含首字等待与传输，尽量排除工具执行。它与服务端纯解码速度有差异 |
| 首 token / 本轮用时 | 采用 `task_complete` 的首字延迟和时长。执行中用本地时钟估计本轮耗时 |
| 推理、缓存写入、额度 | 只显示服务提供方上报的值。推理 token 单列展示，不重复加进输出。额度可用时在面板底部显示 |

Codex 写入 `token_count` 事件时，数字按步骤刷新。生成长回复或等待工具返回期间，数字可能暂时不变。部分中转或自定义模型不会上报所有字段。缺失值显示 —，明确上报的零会显示 0。费用取决于供应商和模型，用量条不估算账单。

## 用量条的工作方式与隐私

这是一个 [Codex 插件](https://developers.openai.com/codex/plugins/build/)和一个原生 Windows 小窗口。用量栏浮在前台 Codex 窗口底部，尝试根据系统提供的编辑框边界对齐。获取不到边界时使用底部居中位置，可手动拖动。它不会改写客户端文件、向网页注入脚本、开启调试端口或代理模型请求。

- 插件通过 [UserPromptSubmit](https://developers.openai.com/codex/hooks/) 启动本机程序。钩子校验会话 UUID，不再以提交提示的会话决定显示目标，不保存提示词或向对话追加文本。
- 程序使用 Windows 自带的 WinSQLite 只读查询 `%CODEX_HOME%\.codex-global-state.sqlite` 中的 `desktop-last-route-v1`，兼容单独的路径字符串和带 `route` 字段的对象，只接受 `/local/<UUID>`。缺少该项、多个账户的记录有歧义、找不到文件或格式不支持时，保持等待，可手动固定。
- 程序只读扫描 `%CODEX_HOME%\sessions`，未设置时使用 `%USERPROFILE%\.codex\sessions`。会话文件本身含有聊天内容。解析器按行筛选会话元数据、时间和用量，不复制会话或写出正文。
- 名称来自 `%CODEX_HOME%\session_index.jsonl`。按 ID 取最后一条有效记录，仅为菜单里的会话保留内存缓存。为限制开销，最多读取文件末尾 8 MiB，单行上限 32 KiB。缺失、锁定、格式变化或超出范围时，面板显示「暂无名称」。隐藏开关控制显示，名称不会另存到偏好文件。
- 程序仅在 `%LOCALAPPDATA%\Ciallo` 下保留编译产物、布局偏好和退出标记。旧版留下的 `session.id` 不再读取。用量条运行期间不发起网络请求，不设置开机自启。
- 桌面客户端名称、辅助功能树或 JSONL 格式的更新可能影响定位和统计。远程云端任务、浏览器版 ChatGPT 和普通 CLI 会话不在默认范围内。

## 开发和验证

在 Windows PowerShell 中，从仓库根目录分别运行两套测试。用量条测试使用虚构会话，覆盖路由、切换、改名、隐私、坏行、缺失索引和多种 DPI，构建结果与样图保留在 `.build`。配套工具测试使用内存数据库及隔离的虚构配置，不访问真实账号。Windows x64 试用包内的 `runtime\node.exe` 只用于余额工具，可按[核验说明](extras/cc-switch-usage/README.md#核对试用包)检查。

```powershell
.\tests\test.cmd
node --test extras/cc-switch-usage/test/usage.test.mjs extras/cc-switch-usage/test/launcher.test.mjs
```

### 自行打包与核对

可用 Python 3.11+ 运行 [tools/package.py](tools/package.py)。脚本按文件清单打包，不会扫描个人目录。下列命令使用新的输出目录。第二个参数指向自行下载的 [Node.js 官方 ZIP](https://nodejs.org/dist/v26.13.0/node-v26.13.0-win-x64.zip)，省略 `--node-zip` 和它的路径就只生成源码包。

```powershell
py -3 -B -X utf8 tools/package.py .build/交付 --node-zip .\node-v26.13.0-win-x64.zip
```

脚本会校验发行包、运行时和许可证的 SHA-256，逐个回读压缩包成员。试用包仅比源码包多 `runtime/node.exe`、`runtime/LICENSE` 和 `SHA256SUMS.txt`。不同压缩库可能产生不同的 ZIP 字节，复核内容时可以对照自己构建的文件清单。请从可信来源获取外部校验值，包内清单只用于核对内容。

[MIT License](LICENSE) · 独立社区项目，与 OpenAI、DeepSeek、CC Switch 和 Lacanien 无隶属关系。
