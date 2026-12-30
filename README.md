<div align="center">

# 内存小憩（MemGuard）

**让内存歇一会儿。** 常驻托盘的 Windows 10 / 11 便携内存守护工具。

### 主打：游戏 · JVM · AI 软件 / 直播创作多开的内存守护与泄漏预警

[![Latest release](https://img.shields.io/github/v/release/Leroes39/MemGuard?label=release&color=2ea44f)](https://github.com/Leroes39/MemGuard/releases/latest) [![License: MIT](https://img.shields.io/badge/license-MIT-2ea44f)](LICENSE) [![Platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011%20x64-2ea44f)](#下载与使用) [![Portable](https://img.shields.io/badge/portable-no%20install-1f6feb)](#下载与使用) [![JVM](https://img.shields.io/badge/JVM-monitor%20%2B%20GC-6f42c1)](#主打一jvm-集成与全应用泄漏--线程守护) [![AI & Creator](https://img.shields.io/badge/AI%20%2F%20Creator-protect-ff69b4)](#主打二ai--直播--创作多开守护v140-新增)

**欢迎点个 [⭐ Star](https://github.com/Leroes39/MemGuard) 支持一下！** ｜ [下载最新版](https://github.com/Leroes39/MemGuard/releases/latest) · [详细使用说明](使用说明.md) · [GitHub Issues](https://github.com/Leroes39/MemGuard/issues)

<img src="shot-simple-miku.png" alt="内存小憩 · 简洁页（初音未来主题）" width="840" />

<sub>当前版本 <b>v1.4.4</b> · 简洁页右上角可直接「检测更新」 · 发现新版弹出简洁更新日志，可稍后或立即直链下载 · 截图为早期版本界面</sub>

</div>

---

## 一分钟看懂：现在主打什么

内存小憩是给 **16GB 办公机 + 游戏本** 准备的内存守护工具：在右下角托盘安静驻留，自动整理可回收内存；同时重点照顾 **游戏、Java/JVM、AI 工具、直播和创作软件** 这些真正吃内存的场景。

| 方向 | 它做什么 | 它不能做什么 |
|---|---|---|
| **游戏内存守护** | 启动游戏前深度预清理；游戏中保护游戏、反作弊与模组辅助进程；黑夜君临 / Apex / 我的世界专项阈值与提醒 | 不读写游戏内存、不杀进程、不能修复游戏本身泄漏；真实内存不够仍需减模组/加内存 |
| **JVM 集成** | 识别所有 java.exe / javaw.exe；审计 -Xmx / -Xms / GC 参数；Agent 或 jcmd 读取堆/GC/线程；手动 GC；可选 autoGc；全应用泄漏/线程预警 | **GC 只能回收垃圾对象**；存活线程与仍被引用对象清不掉；堆再大只是延后 OOM，不是修泄漏 |
| **AI / 直播 / 创作多开守护** | OBS/直播姬、Unity/Unreal/Godot、剪映/Blender/Resolve、常见 AI 客户端与本地模型工具**默认不被整理**，避免掉帧、模型重载、编辑器卡顿 | 只按进程名保护，不读内容/不注入；**网页版 AI 平台无法按标签识别**；多开卡顿是资源总量不足，清理工具不能增加硬件 |
| **系统级整理 + 虚拟内存** | 所有自动整理统一深度整理（后台工作集、待机缓存、修改页、系统文件缓存）；虚拟内存预设/自定义/选盘 | 不自动改虚拟内存、不结束进程；不保证帧数；真实泄漏仍需保存后重启/修复软件 |
| **项目入口 + 检测更新** | 简洁页右上角 / 设置页 / 托盘 / CLI 均可查项目地址与最新版本；发现新版本弹窗展示简洁更新日志，「立即更新」直链下载；API 限流时自动回退 | 只在手动点击时联网；不自动下载/覆盖程序；GitHub 在部分网络可能超时 |

> **一句话定位：** 把“能安全解决的部分”做好——可回收的系统内存、JVM 垃圾回收、参数审计、可疑增长/线程预警、AI/创作工具不被误整理；**不制造“解决所有内存泄漏”的假象。**

> **最新 v1.4.4（已开源）**：项目以 **MIT License** 开源，源码位于 `src/`、`assets/` 与 `build.ps1` / `build-jvm-agent.ps1`；修复简洁页右上角「检测更新」按钮外的淡色方块（静态切片 + 主题 Pulse / 背景漂移动态同步，100%–200% 缩放离屏验证逐像素一致）；顺手清理自身 Process 句柄、修复 JvmInspector.Audit(null) 空引用、修正检测更新文案；使用说明精简为 11 节（不再包含更新历史）。**v1.4.3**：内存优化——新增自身工作集回落机制（启动/清理后或自身工作集偏高时自动 Trim 自己，只清 MemGuard 自身），可见窗口启动后 1–15 秒约 11.4–18.7 MB，不再出现此前偶发的 70–90 MB 任务管理器读数。**v1.4.2**：发现新版本时弹出更新窗口，展示简洁更新日志与「稍后 / 立即更新」；点「立即更新」直接打开便携 ZIP 直链下载。**v1.4.1**：简洁页右上角新增「检测更新」按钮；**v1.4.0**：设置页「项目与更新」、托盘「项目地址（GitHub）」与直播/创作/AI 多开守护。

---


## 写在前面：为什么会有它

一开始这只是给自己写的小工具。

玩《我的世界》这类游戏、装了一堆 Mod 之后，内存经常被慢慢吃满。试过不少清理软件，大都是一次性清理——**点一下清一次，不点就不清**；可打游戏时不可能一直切出去手动点。于是就有了内存小憩：把清理自动化，游戏启动前先做一次深度整理；游戏过程中，在到达阈值或周期时**持续整理可回收的内存**，同时不碰游戏进程本身，尽量把“垃圾 Mod 或游戏内存优化不到位把内存慢慢占满”的压力接住。

后来想想，自己遇到的问题大概也不是我一个人遇到，就顺手整理出来发布，给同样被内存问题困扰的人也用用。

> **作者原话**：“我本意是想利用ai来利好我自己，最终发现开发完成度挺高就发出来给大家用用，如果有什么bug可以联系我，如果觉得软件好请点个star”

- 作者：**路人酒九**（B站：**路人酒九**）

它不是万能药：整理只能回收可回收的缓存与工作集；游戏自身的真实泄漏、提交内存上限、Mod 或画质导致的内存溢出，仍然需要减模组、调画质、加内存或重启游戏。但如果你也在游戏里被内存慢慢涨满困扰，希望它能帮你多撑一会儿。具体边界都老实写在[已验证 / 未验证](#已验证--未验证诚实声明)里。

## 主打一：JVM 集成与全应用泄漏 / 线程守护

### 所有 Java 进程，而不只是 Minecraft

v1.3.0 起，内存小憩会识别**所有 java.exe / javaw.exe**（Minecraft、Minecraft 服务端、其他 Java 游戏/软件），并做三件事：

1. **启动参数审计（无需设置）**：读取 `-Xmx` / `-Xms` / GC 类型 / `-javaagent`；当最大堆 ≥ 物理内存 62% 时提醒（例如 16GB 机器配 12GB 堆≈76%，建议约 ≤9.5GB、优先 8–10GB）；`-Xms=Xmx` 过大、已提交≫已用、堆使用率≥90% 也会给建议。**不改你的启动参数或游戏文件。**
2. **JVM 堆 / GC / 线程遥测**：
   - **推荐（无需 JDK）**：在启动参数加入 `-javaagent:"<程序目录>\tools\jvm\MemGuardJvmAgent.jar"`。Agent 每 2 秒把堆已用/已提交/最大、GC 次数/耗时、线程数与峰值写入 `%TEMP%\MemGuardJvmAgent-<pid>.stats`；MemGuard 自动读取并在简洁页/日志提醒。Agent 只读标准 JMX 指标，不修改游戏类、不联网、不结束 JVM。
   - **已装 JDK**：Java 同目录/`JAVA_HOME`/PATH 有 `jcmd.exe` 时自动用 `jcmd <pid> GC.heap_info` 只读读取堆（无需 Agent）。
   - 两者都没有时只做参数审计并在 `--jvm-status` 提示如何启用。
3. **显式 GC + 可选托管 GC**：
   - `tools\MemGuardCli.exe --jvm-status`：列出所有 Java 进程、堆/线程/GC、参数审计建议。
   - `tools\MemGuardCli.exe --jvm-gc [PID]`：**你手动执行时**才触发一次 GC（不写 PID 时优先 Minecraft）；有 Agent 时写请求文件，有 jcmd 时执行 `jcmd <pid> GC.run`，并显示前后堆。
   - **可选托管**：`-javaagent:"...\MemGuardJvmAgent.jar"=autoGc=88`（堆用到 88% 时由 Agent 最多每 60 秒 GC 一次；**默认关闭**，首次建议先只监控）。
4. **全应用泄漏/线程增长预警（不止 JVM）**：
   - 私有内存增长监测覆盖所有非系统用户进程（≥500MB 基线；重点应用/游戏仍 300MB）：约 ≥3 分钟增长 ≥300MB 且 ≥20% 时日志 WARN（15 分钟节流）。
   - **线程数持续增长监测**覆盖所有用户进程（≥3 分钟线程数 +20 且 +20%）+ JVM 堆低点上涨告警（近 1 分钟最低点较 2–6 分钟前 ≥256MB 且 ≥20%）。
   - 这些只是**尽早发现 + 给建议**；GC/工作集整理清不掉仍在运行的线程与被引用的对象。

### 必须说清楚的边界

- **GC 只回收垃圾对象**；线程、静态集合、native/元空间、仍被引用的对象不会被回收。**堆开再大也只是延后 OOM，不能修复泄漏。**
- 所谓的“托管 GC”只能缓解垃圾堆积；如果 GC 后堆低点仍不断上涨或线程持续增长，通常是真实泄漏 → 需要修复/更新 Mod 或软件、合理设置 `-Xmx`，并保存后重启。MemGuard **不会自动注入 Agent、不会自动 GC（除非你显式启用 autoGc）、不会自动杀/重启游戏**。
- JVM 21 虚拟线程可能不计入 ThreadMXBean；线程/堆增长告警是启发式，可能有正常波动带来的误报，请结合日志与 spark/JConsole 判断。
- 参考社区反馈（Tamamo 等）：清理内存的 Mod 清不了垃圾线程；堆再大（80GB）也会周期性 OOM；本工具把“线程增长/堆低点上涨”做成预警，但真正修复仍需 Mod/软件作者或重启。

---

## 主打二：AI / 直播 / 创作多开守护（v1.4.0 新增）

社区里有人同时开 5 个游戏制作、2 路直播、两本视觉小说、在线做视频——先说清楚：**这种卡顿是内存/显存/CPU 总量不够，不是内存泄漏，清理工具不能凭空让它变流畅。** 能做的安全优化是：**不把正在干活的生产力、直播和 AI 工具当“后台缓存”去整理**，避免直播掉帧、模型反复重载或编辑器卡顿。

- v1.4.0 起，MemGuard 默认**不整理**直播、游戏制作、视频创作与常见 AI 工具的工作集（即使“深度整理”也不动）：OBS / 直播姬 / 常见直播伴侣；Unity / Unreal / UE4 / UE5 / Godot / RPG Maker / Ren'Py；剪映 / CapCut / Blender / DaVinci Resolve / Premiere；ChatGPT / Claude / Cursor / Windsurf、Ollama / LM Studio / ComfyUI / Stable Diffusion WebUI / SillyTavern、Cherry Studio / Chatbox、豆包 / Kimi / 通义 / 元宝 / 文心一言 / 智谱清言 / 讯飞星火 / Trae 等（按进程名前缀保守匹配；未覆盖的请加入「永不整理的进程名单」）。
- **只按进程名保护**：不读取聊天/提示词/模型/工程内容，不注入、不改变 GPU/编码/画质设置。
- **网页版 AI 平台**（浏览器标签中的可灵、即梦、网页版 ChatGPT/豆包等）没有独立进程，无法按平台识别或单独优化；由浏览器与网页自身管理。
- **诚实边界：多开卡顿不是内存泄漏。** 同时开多个游戏制作、两路直播、视觉小说、在线视频时，核心问题是物理内存、显存与 CPU 总量不足，任何清理工具都不能凭空增加资源。MemGuard 能做的是保护这些程序不被误整理、清理其他后台可回收内存；真正流畅需要 32GB+ 内存、足够显存、关闭闲置工程/标签/后台、降低直播码率与画质。**如果你的工作流本身超出现有硬件能力，请先升级内存/显存，而不是依赖清理工具。**

---

## 更多能力：自动整理、游戏专项、办公与虚拟内存

### 自动整理：全部使用深度整理

- 达到阈值（High/Critical）、到周期、重点应用维护、游戏启动预清理——**所有后台自动触发都执行深度整理（与“一键轻松”同级）**；“轻量整理”仅保留为手动按钮与 CLI `--clean light`。阈值冷却、无效退避与保护规则仍然生效。
- **办公模式**深度整理可包含前台应用与 Shell（为了回收更充分）；**游戏模式**则跳过前台窗口、Explorer/开始菜单与游戏/反作弊/模组辅助进程。
- 不结束任何进程、不自动重启/关机、不修改系统服务或注册表、默认不注入/不读写游戏内存；可选 JVM Agent 仅在显式启用时通过 JMX 读取堆/GC/线程统计。

### 游戏专项（不碰游戏）

- **黑夜君临（含哈基米等模组）**：自动识别 `nightreign*` / `*hajimi*`（即使游戏名单被改）；启动预清理强制深度整理；游戏阈值临时 84%→80%；保护游戏、EAC、ModEngine/ME3 与哈基米辅助进程；更早的占用提醒（≥4GB 且 55% 或 ≥8GB）。
- **Apex Legends**（`r5apex*`）：启动深度预清理；阈值 84→81%；保护游戏与 EAC。
- **我的世界**：支持基岩版 `minecraft.windows` 与 Java 版（`javaw/java` 命令行含 minecraft/fabric/forge/neoforge/quilt/mojang，WMI 只读 + 10 秒缓存）；阈值 84→81%；Java/基岩版进程动态保护、默认永不整理；提醒提前；保护模组辅助进程。
- **所有游戏**：游戏进程默认**不被整理**（高级开关默认关闭）；EAC / GuardIT / BattlEye 等反作弊与常见游戏辅助均在保护名单；“游戏启动前预清理”先腾出后台与缓存。
- **全应用内存/线程泄漏监测（v1.3.0）**：私有内存增长监测扩展到所有非系统用户进程（基线 ≥500MB；重点应用/游戏仍 300MB），新增线程数持续增长告警；满足“≥3 分钟、增长≥300MB 且≥20%”写日志提醒（15 分钟节流），**不会自动杀进程**；真泄漏只能靠保存重启/减模组/修复 Mod。

### 办公重点应用

WPS / AutoCAD 系列（15 项默认名单，可自行增删）运行时，处于办公模式且到达 10 分钟周期复查时，**即使内存未到阈值也会做一次深度维护**；这些应用的工作集 ≥50MB 即纳入整理。发现疑似累积时日志会给出提醒。

### 虚拟内存（页面文件）

- 查看当前模式、路径/多页面文件、初始/最大、已分配/已用/峰值、各盘剩余；
- 预设：系统管理 / 4 / 8 / 12 / 16 / 24 / 32 GB；**自定义初始/最大（1–64 GB，初始≤最大）**；
- **选择页面文件所在盘符**（显示各盘剩余与当前页面文件盘）；换盘会移除其他盘旧设置，避免多个页面文件；磁盘空间按“最大 + 512MB”校验；
- 需管理员权限 + 二次确认；本软件不会自动改、不会自动重启；通常重启后生效。

### 界面与交互

- **简洁 / 专业** 随时切换并记住选择；专业模式：总览、进程、设置、日志。
- **7 套主题**：多巴胺、蜜桃汽水、马卡龙、抹茶奶盖、海盐柠檬、**初音未来**、毛玻璃（已移除“霓虹夜”）。
- **流动环形进度**：所有变化（含 ±1%）都从当前值连续弹簧过渡，不跳格、不过冲；独立子控件只重绘环形区。
- **左侧「今日守护」**与主卡片虚拟内存行；**设置页滚动**采用整页静态位图缓存 + 15ms 节流移动子控件 + 滚动暂停背景漂移（离屏基准 0.209ms/帧，旧整页 63.9ms/帧）。
- **Q 弹按钮**：只让药丸背景/阴影弹性变化，文字与图标固定居中、不缩放不跳动。
- 四开关：自动守护、游戏模式（手动）、开机自启、管理员模式偏好；关闭管理员模式后下次直启普通权限、不再弹 UAC，自启切换为启动项/计划任务。
- 关闭窗口 = 最小化到托盘；右键托盘退出；第二实例会自动唤出已有窗口；支持 `--minimized`、`--no-elevate`、`--data-dir`。
- **项目与更新（v1.4.0）**：设置页底部「项目地址」「检测更新」；托盘菜单「项目地址（GitHub）」；**v1.4.1 起简洁页右上角直接有「检测更新」按钮**；侧栏版本 v1.4.1。

---

## 实测截图

以下截图来自实际运行的本软件（Windows 10 22H2 / 16GB / 非管理员受限模式，1000×660 窗口）。

### 整理完成与 Toast

![整理完成 Toast](shot-simple-toast.png)

- 整理完成后弹出可见的弹性提示（实测释放约 696 MB），今日守护卡片同步更新为 4.73 GB / 3 次 / 11:03。

### 毛玻璃主题

![毛玻璃主题](shot-glass.png)

### 设置页 · 虚拟内存卡片

![设置页](shot-settings-vm.png)

- 详细显示当前模式、页面文件路径/数量、初始/最大、已分配/已用/峰值、所在盘剩余；
- 支持 8 个预设、**自定义初始/最大（1–64 GB，初始≤最大）**、**盘符选择**（C:/D:/E:…，显示各盘剩余与当前页面文件所在盘）；
- 修改需管理员权限并在确认框中确认；通常重启后生效；本软件不会自动重启，也绝不会自动改。非管理员只能查看，“应用”按钮禁用。

![8GB 预设联动](shot-vm-preset.png)

![自定义大小与盘符选择](shot-vm-drive.png)

---

## 已专项优化的游戏与办公软件

### 游戏

| 游戏 | 自动识别的进程 | 专项优化 |
|---|---|---|
| **艾尔登法环：黑夜君临**（含哈基米等模组） | `nightreign*`、`*hajimi*`（即使游戏名单被改也能识别） | 启动前**深度预清理**；游戏阈值 84%→**80%**；保护游戏、EAC/GuardIT、ModEngine/ME3 与哈基米辅助进程；占用提醒提前（≥4GB 且 ≥55%，或 ≥8GB） |
| **Apex Legends** | `r5apex*`（含 `r5apex_dx12`） | 启动前**深度预清理**；游戏阈值 84%→**81%**；保护游戏与 EAC；占用提醒提前（≥4GB 且 ≥55%，或 ≥8GB） |
| **我的世界 Minecraft** | 基岩版 `minecraft.windows` / `minecraft`；Java 版 `javaw`/`java` 命令行含 minecraft/fabric/forge/neoforge/quilt/mojang（WMI 只读，10 秒缓存） | 启动前**深度预清理**；游戏阈值 84%→**81%**；**Java/基岩版游戏进程默认永不被整理**；保护模组辅助进程；占用提醒提前（≥4GB 且 ≥60%，或 ≥6GB） |
| **其他游戏** | 可在游戏名单中增删 | 自动进入游戏模式：启动预清理（开启时）+ 阈值触发自动深度整理；**不整理游戏进程**、跳过前台与 Explorer；保护 EAC/BattlEye/反作弊与常见游戏辅助 |

> 游戏专项在“自动识别游戏”开启时生效；所有自动整理（预清理、阈值、周期）均为深度整理（同一键轻松级）；游戏进程默认永不被整理，默认**不读/不写游戏内存、不注入、不杀进程**（可选 JVM Agent 由你在启动参数中显式添加，仅读取 JMX 堆/GC/线程统计）。

### 办公软件

| 软件 | 默认识别的进程（可在设置中增删） | 优化 |
|---|---|---|
| **WPS Office** | `wps`、`wpp`、`et`、`wpspdf`、`wpscloudsvr`、`wpscenter`、`wpsupdate`、`wpsnotify`、`wpscloud`、`wpsmail` | 办公模式每 10 分钟周期复查到点做一次**深度维护**（即使内存未达阈值）；工作集 ≥50MB 即纳入整理；泄漏监测（私有内存约 ≥3 分钟增长 ≥300MB 且 ≥20% 时日志提醒） |
| **AutoCAD 系列** | `acad`、`acadlt`、`acadstart`、`acadltstart`、`acwebbrowser` | 同上：周期深度维护、≥50MB 纳入、泄漏监测 |
| **可自行增删** | 设置 → 游戏与保护 → 重点应用名单（每行/逗号/分号分隔） | 把任何办公软件进程名加入即可获得同样守护 |

**如果你的游戏、办公、创作或 AI 软件需要特别优化，欢迎联系我**：B站 **路人酒九** ｜ GitHub Issues。告诉我软件名/进程名与使用场景，后续版本会考虑加入专项优化。

---

## 项目地址与检测更新（v1.4.0 新增，v1.4.1 简洁页入口）

### 项目地址入口

- 专业模式 → **设置** → 页面底部「项目与更新」→「项目地址」；
- 或右键**托盘菜单** →「项目地址（GitHub）」；
- 项目主页：<https://github.com/Leroes39/MemGuard> ｜ Releases：<https://github.com/Leroes39/MemGuard/releases>
- CLI 的 `--help` 也会显示项目地址。按钮只打开默认浏览器访问上面的公开网址。

### 检测更新（仅手动触发）

- **界面**：**简洁模式右上角「检测更新」按钮（v1.4.1 新增）**；专业模式 → 设置 → 页面底部「项目与更新」→「检测更新」；**CLI**：`tools\MemGuardCli.exe --check-update`。
- **简洁页按钮（v1.4.1，v1.4.2 增强）**：点击后后台请求 GitHub Releases（按钮禁用并显示“检测中…”）；发现新版本时弹出**与软件同款风格的圆角主题更新窗口**（主题背景 + 卡片 + 胶囊按钮，无系统标题栏）：显示当前 → 最新版本、**从 Release 说明提取的简洁更新日志**，以及「稍后」「立即更新」两个按钮；点「立即更新」在默认浏览器打开便携 ZIP 的**直链下载**（优先使用 Release 资产的 browser_download_url；API 不可用时按 tag 构造直链），点「稍后」关闭；已是最新/失败仍弹框提示，失败时提示可从托盘「项目地址（GitHub）」手动查看。设置页「检测更新」发现新版时同样弹出该窗口。
- 只有你点击按钮或运行命令时才会访问 GitHub Releases：先请求公开的 Releases API（`api.github.com`）；若 API 被限流或失败，会自动回退读取 `github.com/Leroes39/MemGuard/releases/latest` 的跳转页。最多等待约 10 秒。
- 结果：显示当前版本与最新公开版本；发现新版本时显示下载页（`releases/tag/vX.Y.Z`）；已是最新则提示；失败时说明原因，并提示点「项目地址」手动查看。
- **检测源在哪里？是直接调 Git 吗？** 更新检测在 `src/Core/UpdateChecker.cs` 实现，**不是调用 git**（不 clone、不 fetch 仓库）；只是匿名读取 GitHub 公开的 Releases 信息：
  - 主源：GitHub Releases API `https://api.github.com/repos/Leroes39/MemGuard/releases/latest`（读取最新 Release 的 tag、发布页、更新说明与 ZIP 资产直链）；
  - 回退：API 被限流（403/429）或失败时，请求 `https://github.com/Leroes39/MemGuard/releases/latest` 并从跳转后的地址解析最新 tag，再按 tag 构造 ZIP 直链；此时拿不到更新说明，弹窗会显示回退提示；
  - 超时约 10 秒；版本号按数字比较（1.10.0 > 1.9.9）；不登录、不带设备信息、不自动检查/不后台轮询。
- **不自动检查、不后台轮询、不发送设备信息/使用数据、不遥测**；其他功能仍然本地运行。
- CLI 退出码：`--check-update` 检测完成（无论是否发现新版）为 0；网络/接口失败为 1。
- 注意：GitHub 在不同网络环境可能超时或被限流；此时工具会给出原因，不影响任何本地清理功能，可稍后重试或手动打开项目地址。

---

## 软件自身占用多少内存？

**任务管理器「内存」列实测：约 21 MB（截图读数 21.2 MB，CPU 约 0.1%）。**

这是日常最直观、也最该看的数字。其余口径一并列出，避免混淆：

| 口径 | 实测值 |
|---|---|
| **任务管理器「内存」列（私有工作集，Working Set - Private）** | **约 21 MB**（约 20.5–21.5 MB 波动；任务管理器截图 21.2 MB） |
| 完整工作集（包含共享 DLL；性能页/进程对象的 Working Set） | 约 62–68 MB |
| 私有提交 / 提交大小（PrivateMemorySize64，任务管理器「提交大小」） | 约 107–113 MB |
| 峰值工作集（运行以来最高） | 约 151–158 MB |
| CPU（截图瞬时值） | 约 0.1% |

- **口径说明**：之前本文写过 64–68 MB，那是“完整工作集”（含共享 DLL 与运行时页面），不是任务管理器默认显示的“内存”列；Windows 任务管理器「内存」列显示的是**私有工作集**，本次实测约 **21 MB**。两个数都对，但日常看任务管理器就是 ~21 MB。
- **测试环境**：v1.1.2 · Windows 10 专业版 22H2 · 16 GB 内存 · 专业模式界面打开 · 进程当时已连续运行约 1.5 小时（期间多次自动深度整理）；CIM `Win32_PerfFormattedData_PerfProc_Process.WorkingSetPrivate` = 21,536,768 B（约 21.5 MB）；任务管理器截图读数 21.2 MB。
- **可复现**（PowerShell，管理员/普通均可）：

```powershell
Get-CimInstance Win32_PerfFormattedData_PerfProc_Process -Filter "Name='MemGuard'" |
  Select-Object Name, @{n='内存_MB';e={[math]::Round($_.WorkingSetPrivate/1MB,1)}},
                     @{n='完整工作集_MB';e={[math]::Round($_.WorkingSet/1MB,1)}},
                     @{n='提交_MB';e={[math]::Round($_.PrivateBytes/1MB,1)}},
                     @{n='CPU_%';e={$_.PercentProcessorTime}}
```

- **v1.4.3 内存优化复测（2026-12-29，可见窗口、隔离实例，同口径 WorkingSetPrivate）**：启动后 1–15 秒约 **11.4–18.7 MB**（完整工作集 WS 20–34 MB），未再出现此前偶发的约 75 MB 启动峰值。v1.4.3 新增**自身工作集守卫**：启动前 20 秒每 2 秒最多检查一次、之后每 12 秒最多一次，仅在自身完整工作集 ≥56 MB（或每次整理后仍高于阈值）时调用 `EmptyWorkingSet` 回收 **MemGuard 自己**的常驻工作集；只清自己，不碰其他进程/配置/数据，也不减少私有提交（可见窗口约 96–98 MB）。
- 说明：约 21 MB 是 **v1.1.2** 的实测常驻私有工作集。**v1.4.2 复测（2026-12-29，隔离实例，同口径 WorkingSetPrivate）**：可见简洁页启动后 10–45 秒约 **16.5–18.4 MB**（启动/自动清理瞬时峰值约 75 MB，数秒后回落；60 秒采样 23.3 MB）；隐藏到托盘约 **17.7–19.8 MB**；完整工作集约 31–34 MB（可见）/ 48–51 MB（托盘）；私有提交约 98–103 MB（可见）。与 v1.1.2 的 21 MB 基线相当或更低；长时间运行与多页面操作（尤其设置页位图缓存、检测更新加载）后会有波动，以任务管理器实测为准。

---

## 下载与使用

### 系统要求

- Windows 10 / 11 x64（本机验证于 Windows 10 Pro 22H2 build 19045）
- .NET Framework 4.x（Windows 10/11 自带；无需额外安装运行库）
- 约 10 MB 磁盘占用；数据目录 `data\` 存放 config.json / stats.json / memguard.log
- 管理员权限可选：受限模式下仍可整理用户进程工作集；系统级清理（待机列表/修改页/系统缓存/计划任务自启）需要管理员

### 安装（便携版，免安装）

1. 在 [Releases](https://github.com/Leroes39/MemGuard/releases/latest) 下载最新 `MemGuard_vX.Y.Z_portable.zip`（内存小憩便携版；解压后为 `内存小憩` 文件夹）并解压到可写目录（如 `D:\Tools\内存小憩`），**不要在压缩包里直接运行**。
2. 双击根目录的 **`MemGuard.exe`**（默认管理员模式会弹 UAC，点“是”进入完整模式，点“否”自动进入受限模式）。
3. 首次启动默认「简洁模式 + 多巴胺主题」；在右上角可切“专业”，底部色板换主题。
4. 关闭窗口 = 最小化到托盘继续守护；彻底退出：右键托盘 → 退出。
5. 想要开机自启：简洁页/设置里打开「开机自启」（管理员模式下注册计划任务 `MemGuard_AutoStart`，受限模式用当前用户启动项）。

### 目录结构

```text
内存小憩\
├─ MemGuard.exe          ← 主程序（日常只双击这个）
├─ 使用说明.md            ← 简洁使用说明（上手/功能/边界/FAQ）
├─ tools\
│  ├─ MemGuardCli.exe     ← 命令行工具（可选，排障/自动化；含 --jvm-status / --jvm-gc）
│  ├─ SHA256SUMS.txt      ← 交付文件 SHA256 校验清单
│  └─ jvm\
│     ├─ MemGuardJvmAgent.jar  ← 可选 JVM Agent（监控堆/GC/线程；默认不加载）
│     └─ README.txt            ← Agent 启用方法与边界
└─ data\                  ← 你的配置/日志/统计（随使用生成）
```

- 命令行工具已收进 `tools`，避免日常误点；`SHA256SUMS.txt` 同理，普通用户不用理会。
- 命令行用法（在程序根目录）：`tools\MemGuardCli.exe --status`、`--dry-run deep`、`--selftest`、`--show-vmem`、`--clean deep` 等；详见 [使用说明](使用说明.md)。
- 校验下载：`tools\SHA256SUMS.txt` 中的哈希相对程序根目录（`MemGuard.exe`、`tools/MemGuardCli.exe`、`使用说明.md`、`tools/jvm/MemGuardJvmAgent.jar`、`tools/jvm/README.txt`）。

### 数据与隐私

- 默认本地运行：**不自动联网、不遥测、不上传任何数据**；没有账号、没有云端。只有你主动点击「检测更新」或运行 `--check-update` 时，才会向 GitHub Releases 请求公开版本信息（不发设备信息/使用数据）。
- 默认不注入 Agent/DLL、不读写游戏内存、不装驱动、不结束进程；只调用 Windows 标准内存管理 API（`SetProcessWorkingSetSizeEx`、`EmptyWorkingSet`、`NtSetSystemInformation` 等）并读取 WMI 的只读信息。可选 JVM Agent 只在你手动加入启动参数时启用，仅通过标准 JMX 读取堆/GC/线程统计，不修改游戏类。
- 不自动修改虚拟内存、不改注册表/电源计划/显卡设置；虚拟内存只在你在设置页确认后写入一次。
- 纯个人项目，未做代码签名：Windows SmartScreen 可能提示“未知发布者”，请用 `tools\SHA256SUMS.txt` 校验后再运行。

### 命令行示例

```powershell
# 在解压后的程序根目录
.\tools\MemGuardCli.exe --version
.\tools\MemGuardCli.exe --status
.\tools\MemGuardCli.exe --show-vmem
.\tools\MemGuardCli.exe --jvm-status      # 所有 Java 进程：-Xmx 审计 / 堆 / GC / 线程
.\tools\MemGuardCli.exe --jvm-gc          # 手动请求一次 GC（优先 Minecraft；可加 PID）
.\tools\MemGuardCli.exe --check-update    # 手动检测 GitHub 最新版本（不写数据、不上传设备信息）
.\tools\MemGuardCli.exe --dry-run deep
.\tools\MemGuardCli.exe --selftest
.\tools\MemGuardCli.exe --install-startup      # 需在程序根目录结构下运行（可找到上层 MemGuard.exe）
```

---

## 开源与构建（MIT）

本项目以 **MIT License** 开源，源码、构建脚本与公开文档都在本仓库：

- `src/App`：WinForms 界面（简洁/专业模式、主题、设置、更新弹窗）
- `src/Core`：引擎、内存整理、监控（JVM/泄漏/线程）、虚拟内存、配置/日志/自测
- `src/Cli`：命令行工具 `MemGuardCli.exe`
- `src/JvmAgent`：可选的 JVM Agent（Java 8 字节码，源码 `memguard/jvm/Agent.java`）
- `assets/`：应用图标与可选 Agent 预编译 JAR；`build.ps1` / `build-jvm-agent.ps1`：构建脚本

### 从源码构建

环境：Windows 10/11 x64、.NET Framework 4.x（系统自带 `csc.exe`，无需 Visual Studio / NuGet）。

```powershell
# 在仓库根目录
powershell -ExecutionPolicy Bypass -File .uild.ps1 -Target All
# 输出：dist\MemGuard\MemGuard.exe 与 dist\MemGuard\tools\MemGuardCli.exe
```

可选 JVM Agent：仓库已带预编译的 `assets\jvm\MemGuardJvmAgent.jar`；如需从源码重建（需要 JDK 8+，设置 `JAVA_HOME` / PATH，或传 `-Jdk <JDK目录>`）：

```powershell
powershell -ExecutionPolicy Bypass -File .uild-jvm-agent.ps1
```

打包：将 `dist\MemGuard` 与根目录的 `使用说明.md` 一起压成便携版 ZIP 即可（`dist\MemGuard\tools\SHA256SUMS.txt` 可按交付文件重新生成）。

> 公开源码不包含内部测试脚本/测试 JDK、QA 文档与仅本地使用的设备专项内容。发现构建或运行问题欢迎在 Issues 反馈；使用、修改、再分发请遵守 [MIT License](LICENSE)（保留版权与许可声明）。

---

## 已验证 / 未验证（诚实声明）

**v1.4.4 修复与开源（2026-12-30）**

- 修复简洁页右上角「检测更新」按钮外的淡色方块：原因是 `Theme.PaintBackdrop` 内部先 `ResetTransform` 再从缓存 (0,0) 绘制整张页面背景，子控件自己的平移/缩放无效，按钮区域显示成页面左上角色块。新增 `Theme.PaintBackdropForChild(g, pageW, pageH, offsetX, offsetY)`，按 `(-Left,-Top)` 裁切当前页面背景缓存；`SimplePage.PaintUpdateButtonBackdrop` 改调它，胶囊按钮本身绘制不变。
- 离屏逐像素验证：主题背景切片 vs 整页背景在 100% / 125% / 150% / 200% 缩放下 **diffs=0**；实际 PillButton 在 100% / 125% / 150% 下“药丸外 2px 抗锯齿外区域”与页面背景 **diffs=0**，药丸/图标/文字正常绘制。
- 动态同步：主题切换的 Pulse 泛白（约 0.23 秒）与背景漂移（ambient 约 0.14 秒/帧）期间，`MainForm` 通过 `PageBase.OnBackdropRefreshed` 让按钮随页面重绘；`PaintBackdropForChild` 在切片上叠加同样的 Pulse 色调。离屏验证 **4 主题（多巴胺/初音未来/毛玻璃/马卡龙）× Pulse 0/0.8 × 100%/125%/150%/200% 共 32 组**，按钮切片 vs 整页背景全部 **diffs=0**，主题切换/漂移时不会再现色块。
- 顺手修复：`GuardEngine` 缓存并释放自身 Process（避免每 Tick 创建未释放句柄，`_ownPid` 复用）；`MemoryCleaner.TrimOwnWorkingSet` 用 `using(Process)`；`JvmInspector.Audit(null)` 先判空再 `Notes.Clear()`；检测更新文案改为“GitHub Releases（API，失败回退发布页）”。
- 内置自测 **17/17**；本版已同步开源（MIT）并发布 v1.4.4；公开源码经独立裁剪与编译/自测验证。

**v1.4.3 内存优化（2026-12-29）**

- 复现与定位：v1.4.2 在可见窗口启动瞬间/自动清理时可短暂显示约 75 MB WorkingSetPrivate（用户任务管理器曾见 86.7 MB），数秒后回落到 16–18 MB；隐藏托盘约 17.8–19.8 MB。根因是私有提交（可见窗口约 96–98 MB）短暂驻留，而非新增常驻泄漏。
- 修复：新增自身工作集守卫（`MemoryCleaner.TrimOwnWorkingSet` + `GuardEngine.TrimOwnWorkingSetIfNeeded`）：仅在自身完整工作集 ≥56 MB 时，于启动/清理后或周期检查中 Trim **MemGuard 自身**；只影响自己，不碰其他进程。可见窗口实测 1–15 秒 WorkingSetPrivate **11.4–18.7 MB**，未再出现 70–90 MB；隐藏托盘 17.8–19.8 MB。私有提交仍约 96–98 MB（可见），属同口径历史水平。
- 内置自测 **17/17**；QA 回归见 Release 与 QA 报告。

**v1.4.2 新增功能验证（2026-12-29）**

- 内置自测 **17/17**；CLI `--version` = v1.4.2；FileVersion=1.4.2.0 / ProductVersion=1.4.2；QA 独立回归通过（版本/哈希/图标/便携解压/回归套件，详见 Release 说明与 QA 报告）。
- 更新弹窗：发现新版本时弹出**与软件同款风格的圆角主题卡片窗口**（无边框、主题背景/卡片、自绘简洁日志、胶囊按钮；不是系统 MessageBox/TextBox）；简洁页与设置页共用；点「立即更新」打开便携 ZIP 直链（优先 Release asset 的 `browser_download_url`，回退路径按 tag 构造 `releases/download/<tag>/MemGuard_<tag>_portable.zip`）；点「稍后」/Esc 关闭。
- 简洁页按钮去白框：`PillButton.PaintBackdrop` + `SimplePage.PaintUpdateButtonBackdrop` 在按钮区域重绘页面同款背景（坐标换算+裁剪），不再出现白色方块；其他按钮沿用原绘制。
- 内存复测（lead，隔离实例）：可见简洁页 10–45 秒 WorkingSetPrivate 约 16.5–18.4 MB（启动瞬间约 75 MB、数秒回落；60 秒 23.3 MB）；托盘隐藏约 17.7–19.8 MB；完整工作集约 31–34 MB / 48–51 MB；与 v1.1.2 的约 21 MB 基线相当或更低，未出现常驻增长。
- 纯函数：`ParseReleaseJson`（tag/发布页/摘要/资产直链）、`BuildReleaseSummary`（提取 ≤5 行简洁日志、去除 Markdown/下载/SHA 噪声）、`BuildDirectDownloadUrl`（非法 tag 回退 Releases 页）均已加入内置自测并由 QA 复核。
- **未验证**：更新弹窗的实际视觉/按钮点击/浏览器直链下载未做前台目视（本轮未启动可见 GUI；QA 做源码与编译核对）；真实“发现新版本”弹窗需等发布 v1.4.2 后用旧版本触发验证；真实 OBS/Unity/AI 多开环境、管理员/UAC、DPI、长时间采样仍未验证。

**v1.4.1 新增功能验证（2026-12-29）**

- 内置自测 **17/17**；CLI `--version` 显示 v1.4.1，FileVersion/ProductVersion 1.4.1.0/1.4.1。
- `UpdateChecker.CurrentVersion = 1.4.1`；设置页「项目与更新」、简洁页「检测更新」、`--check-update` 共用同一更新源与版本比较逻辑（`src/Core/UpdateChecker.cs`）。
- 简洁页按钮源码/编译核对：右上角 Refresh 图标按钮，位于标题行右侧（116×32 逻辑像素），副标题宽度避让；点击禁用+Loading+"检测中…"，后台线程检测后 BeginInvoke 恢复；**v1.4.2 起发现新版本弹出主题更新窗口**，已最新/失败弹提示；**未做前台点击与视觉验收**（QA 源码/编译核对）。
- 真实更新检测：API 不可用自动回退 `releases/latest` 的逻辑沿用 v1.4.0 实测；v1.4.1 Release 发布后，v1.4.0 用户点检测可发现 v1.4.1（需在旧版上实测确认）。

**v1.4.0 新增功能验证（2026-12-29，lead 后台实测；详细 QA 结果见发布记录）**

- 内置自测 **17/17**（新增 UpdateChecker 版本解析/比较/状态文案、项目地址常量、直播/AI 保护与普通应用不误伤断言）。
- 纯函数：`v1.5.0 > 1.4.0`、`v1.10.0 > 1.9.9`、相同版本不提示、`v1.4.0-rc1` 规范化；项目地址常量正确。
- 真实网络：`--check-update` 在 GitHub API 返回 403 限流时自动回退 `releases/latest` 并成功解析最新公开版本（当时为 v1.3.0）；返回当前 v1.4.0、最新 v1.3.0、已是最新（当前开发版高于最新公开版）；API 失败路径不会崩溃，会输出原因并 exit 1。
- 保护规则：`obs64`、`Livehime`、`Unity`、`UE4Editor`、`JianyingPro`、`blender`、`ChatGPT`、`Ollama`、`Cursor`、`Doubao`、`ComfyUI` 命中保护；`notepad`、`chrome` 不命中；ProcessSelector 对保护进程跳过（由 QA 独立回归）。
- **未验证/说明**：真实 OBS/Unity/ChatGPT/ComfyUI 多开环境未做长时间实测；网页版 AI 平台无法按标签识别；新设置卡片 UI 的实际点击/视觉未做前台验收（QA 后台源码/编译验证）；GitHub 新版发布后的“发现新版本”分支需在发布后再次验证。

**v1.3.0 新增功能验证（2026-12-29，Windows 10 Pro 22H2，受限模式）**

- 内置自测 **17/17**（新增 JVM 参数解析、过大堆审计、G1/ZGC 堆解析、线程增长告警断言；未增加用例数）
- 真实 **Microsoft OpenJDK 21** 测试进程实测：
  - Agent 模式：`--jvm-status` 正确显示堆/线程/GC/来源=Agent；`--jvm-gc` 通过 Agent 执行（gcRequests 递增）；`autoGc=20` 触发自动 GC（autoGcRuns=1）
  - jcmd 模式（无 Agent）：`--jvm-status` 读取 G1/ZGC 堆；`--jvm-gc` 执行 `GC.run` 并显示前后堆
  - `-Xmx12G` / 16GB 机器审计命中（建议 ≤约 9.5GB），简洁页/日志提醒生成；无 Java 进程时 `--jvm-status` 正常提示
- **未验证**：真实 Minecraft/整合包长时间运行、真实线程/堆泄漏场景、autoGc 对游戏帧率/停顿的影响、Agent 在各类启动器/反作弊环境下的兼容性；JVM 相关未做前台 UI 截图；完整 QA 回归结果见发布记录。

**v1.1.2 后台回归（历史记录）**

- 内置自测 `--selftest` **17/17**（全部通过）
- 纯逻辑 harness **266/266**、夜之君临 **19/19**、引擎 **52/52**、启动异步 **4/4**、interval 真实周期 **4/4**
- CLI 黑盒 **68/68**、VM CLI **28/28**（含参数拒绝与不写系统）
- 便携解压校验：`tools\SHA256SUMS.txt` 3/3；`tools\MemGuardCli.exe` 默认数据目录为根 `data`；`--install-startup`（隔离目录）能找到上层 `MemGuard.exe`
- 图标 7 帧（16–256），256px 与设计稿逐像素一致；FileVersion=1.1.2.0 / ProductVersion=1.1.2

**可见界面实测（隔离副本，非管理员，1000×660）**

- 初音未来与毛玻璃主题切换/重启保持、7 主题无“霓虹夜”；简洁/专业切换；设置页滚动条拖动；VM 卡片详情/预设/自定义/盘符 C-D-E；非管理员“应用”禁用；一键轻松深度整理（受限模式 7.3 秒释放约 2.83 GB）；轻量整理 0.7 秒约 696 MB；**Toast 可见**；今日守护实时刷新；按钮按下时药丸压扁、文字居中稳定；虚拟内存行位置与去尾缀。
- 修复并回归：选固定 VM 预设后禁用步进器仍显示旧自定义值；重点应用日志误写“轻量整理”；CLI 移入 tools 后的数据目录/自启路径错位；预设切回自定义时步进器保持该预设值（有意行为）。

**仍未经本机实测的项（请按需自行确认）**

- 真实管理员/UAC 全路径：待机列表清空、系统缓存裁剪、计划任务真实注册/卸载、管理员态虚拟内存写入与重启生效、管理员态 VM 确认框
- 真实游戏与反作弊：本机未安装 Steam / 黑夜君临 / Apex / 我的世界；游戏模式、进程保护、预清理用改名测试进程与合成参数验证；未在真实 EAC/GuardIT 环境启动游戏
- 真实 DPI 125%/150%、860×560 最小窗口、8GB 内存档位、托盘隐藏/第二实例唤回/退出全流程、设置保存/恢复默认全流程
- 新构建可见/隐藏态 30 秒 CPU 与滚动逐帧耗时（仅离屏基准与静态审查）；真实帧数收益无法承诺
- 不会修复内存泄漏、不会降低已提交内存、不会结束/自动重启游戏；即使清理了缓存，游戏自身持续增长仍需减模组/降画质/保存重启或加内存

---

## 更新日志

### v1.4.4（2026-12-30）

- 修复简洁页右上角「检测更新」按钮外的淡色方块：按钮背景改画页面背景的正确切片，逐像素对齐（100%–200% 缩放验证）；药丸按钮外观不变。
- 动态背景同步：主题切换 Pulse 与 ambient 漂移时同步重绘按钮切片并叠加同款 Pulse 色调（4 主题 × 2 状态 × 4 缩放 = 32 组离屏比对 diffs=0），避免切换/漂移瞬间又出现色差方块。
- 顺手修复：自身 Process 句柄缓存/释放、JvmInspector.Audit(null) 空引用、检测更新来源文案。
- **MIT 开源**：仓库补齐 `src/`、`assets/`、`LICENSE`、`build.ps1`、`build-jvm-agent.ps1` 与「开源与构建」说明；公开源码剔除测试工具、内部 QA 文档与仅本地使用的设备专项内容。
- 使用说明精简为 11 节（24.9 KB），删除所有版本更新记录与测试流水账。
- 版本 1.4.4。

### v1.4.3（2026-12-29）

- **内存优化 · 自身工作集守卫**：新增 `EmptyWorkingSet` 自身工作集回落；仅当自身完整工作集 ≥56 MB 时触发（启动前 20 秒每 2 秒最多一次，之后每 12 秒最多一次；每次整理后也检查），不触碰其他进程/数据。
- 复测：可见窗口 1–15 秒 WorkingSetPrivate **11.4–18.7 MB**，不再出现此前约 75 MB 的启动峰值；隐藏托盘约 17.8–19.8 MB；私有提交约 96–98 MB（可见）不变。版本 1.4.3。

### v1.4.2（2026-12-29）

- **发现新版本弹窗（v1.4.2）**：弹出与软件同款风格的**圆角主题卡片窗口**（无边框、主题背景/卡片、自绘简洁日志与胶囊按钮），显示当前版本 → 最新版本、从 Release 说明提取的**简洁更新日志**，以及「稍后」「立即更新」；点「立即更新」直接跳转便携 ZIP **直链下载**（优先 Release asset 直链，API 不可用时按 tag 构造），点「稍后」/Esc 关闭。
- **简洁页按钮去白框（v1.4.2）**：`PillButton` 支持 `PaintBackdrop`，简洁页右上角「检测更新」用页面同款背景绘制自身区域，不再出现圆角按钮外的一圈白色方块；其他按钮不受影响。
- `UpdateChecker` 新增 Release JSON 解析（tag/发布页/更新说明/资产直链）、简洁摘要提取与直链构造；CLI `--check-update` 发现新版时同时打印更新摘要、下载直链与发布页。
- 设置页与简洁页检测更新共用同一弹窗；版本 1.4.2。

### v1.4.1（2026-12-29）

- **简洁页右上角新增「检测更新」按钮**：默认简洁模式标题行右侧直接点；检测中禁用并显示“检测中…”，完成后弹窗显示已是最新 / 发现新版本（可一键打开下载页）/ 失败原因；失败时提示托盘项目地址。
- 检测源不变：GitHub Releases API（失败/限流自动回退 `releases/latest`），仅手动点击时联网；不自动检查、不遥测。
- 版本 1.4.1；README/使用说明同步。

### v1.4.0（2026-12-29）

- **项目与更新**：设置页底部新增「项目与更新」卡片（版本、项目地址、状态）；新增「项目地址」按钮与托盘「项目地址（GitHub）」入口；新增手动「检测更新」（设置页按钮 / CLI `--check-update`），仅点击时访问 GitHub Releases，API 不可用时回退 `releases/latest`；发现新版显示下载页，不自动检查、不遥测。
- **直播 / 创作 / AI 多开守护**：默认不整理 OBS/直播姬、Unity/Unreal/Godot/RPG Maker/Ren'Py、剪映/Blender/Resolve/Premiere、常见 AI 客户端与本地模型工具（ChatGPT、Claude、Cursor、Ollama、LM Studio、ComfyUI、ComfyUI/Stable Diffusion、Cherry Studio、豆包、Kimi、通义等）；仅按进程名保护，不读内容/不注入；漏网软件可加入「永不整理的进程名单」。
- 文案与隐私说明同步：由“不联网”改为“不自动联网；仅手动检测更新时访问 GitHub Releases”；版本 1.4.0；新增 `--check-update` CLI。

### v1.3.0（2026-12-29）

- **JVM 集成**：识别所有 Java 进程，审计 `-Xmx/-Xms/GC/-javaagent`；支持 MemGuard JVM Agent 或 jcmd 读取堆/GC/线程；新增 `--jvm-status`、`--jvm-gc`（显式 GC）；Agent 可选 `autoGc` 阈值 GC（默认关闭）。
- **所有游戏/软件的泄漏与线程监测**：私有内存增长监测扩展到所有非系统用户进程（≥500MB 基线）；新增线程数持续增长告警；JVM 堆低点上涨告警；简洁页 JVM/线程提醒。
- 新增 `tools\jvm\MemGuardJvmAgent.jar`（可选 Agent，不自动注入）及说明；版本 1.3.0。

### v1.1.2（2026-12-29）

- 修复 CLI 收进 `tools` 后默认数据目录变成 `tools\data`、`--install-startup` 找不到上层主程序的问题：`AppPaths` 识别 tools 布局并回到程序根目录的 `data`，与界面版共用配置/日志/统计。
- 版本号/文件版本升级 1.1.2.0。

### v1.1.1（2026-12-29）

- `MemGuardCli.exe` 收进 `tools` 子文件夹，避免与主程序并排误点；`SHA256SUMS.txt` 也收进 `tools`。
- 使用文档合并：快速上手并入 `使用说明.md` 文末附录，只保留一份文档。
- 修复 tools 布局引发的 CLI 默认路径问题（于 v1.1.2 完成）。

### v1.1.0（2026-12-29）

- 自动整理全部升级为深度整理（同一键轻松级）；轻量整理仅手动。
- 新增初音未来主题并移除霓虹夜；7 主题。
- 虚拟内存：卡片详情、预设、自定义初始/最大、选择盘符（换盘去旧设置）。
- 简洁页：虚拟内存行移到「上次整理」下方去尾缀；左侧新增「今日守护」；按钮仅药丸 Q 弹、文字稳定；设置页滚动缓存优化；环形进度连续流动。
- 修复固定预设台阶步进器不同步、重点应用日志文案等。

### v1.0.0

- 首个完整版：简洁/专业双模式、7 主题（含毛玻璃）、自动整理、游戏保护、WPS/AutoCAD 重点应用、泄漏监测、虚拟内存查询/预设、管理员偏好、开机自启。

---

## 作者与支持

- 作者：**路人酒九**（B站：**路人酒九**）
- 开发：**路人酒九 & 鲸宝**
- 仓库：`Leroes39/MemGuard`
- 开源协议：[MIT License](LICENSE) ｜ 源码：`src/`、`assets/`、`build.ps1`、`build-jvm-agent.ps1`
- 说明：这是个人自用工具整理后的公开发布页；软件按现状提供，不附带任何明示或暗示担保；使用虚拟内存/系统级清理带来的风险由使用者自行评估。

---

**欢迎点个 Star ⭐！** 如果它让你的电脑轻松了一点，那是最好；有 bug、建议或想申请某个软件的专项优化，欢迎在 GitHub Issues 留言，或到 B站找我：路人酒九。
