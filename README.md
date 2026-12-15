# 一步 · Yibu

**一个按一下快捷键、就在鼠标位置弹出双圈轮盘的 Windows 快捷启动面板。**

*A tiny radial launcher for Windows. Press a hotkey — a two-ring wheel appears at your cursor. Pick a slot, and the app / hotkey / URL runs immediately.*

[![Release](https://img.shields.io/github/v/release/ZDreamPY/yibu?label=release)](https://github.com/ZDreamPY/yibu/releases/latest)
[![License](https://img.shields.io/github/license/ZDreamPY/yibu)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-lightgrey)](#已知限制)

<p align="center">
  <img src="assets/screenshot-wheel.png" width="520" alt="一步 圆盘">
</p>

- 正圆双圈，每圈 8 格、共 16 格，图标永远落在格子正中间、不压线
- 面板跟着当前窗口自动切换：桌面一套、浏览器一套、表格一套，新装软件自动兜底到「通用」
- 两种呼出方式：键盘热键，或「按住右键拖一下 → 松手即执行」的鼠标手势
- 单文件、免安装、不联网、不依赖任何运行库（用系统自带的 .NET Framework）
- 常驻约 **36 MB**

---

## 目录

- [快速开始](#快速开始)
- [怎么用](#怎么用)
- [面板怎么跟着窗口变](#面板怎么跟着窗口变)
- [配置与自定义](#配置与自定义)
- [自己编译](#自己编译)
- [项目结构](#项目结构)
- [技术说明](#技术说明)
- [已知限制](#已知限制)
- [参与贡献](#参与贡献)

---

## 快速开始

**下载**（[最新版本](https://github.com/ZDreamPY/yibu/releases/latest)）：

| 文件 | 说明 |
| --- | --- |
| `yibu-<版本>.exe` | 单文件绿色版，双击即用。放到一个固定文件夹里，卸载就是删掉它 |
| `yibu-v<版本>-win64.zip` | 便携包：exe + 快速上手说明 + 已提取好的系统图标 |

1. 下载上面的 exe，放进一个固定的文件夹（比如 `D:\一步`），双击运行。
2. 右下角托盘出现双环图标，程序就在后台待命了。
3. 按 `Ctrl + Alt + Space`（默认热键），圆盘在你鼠标旁边弹出来。
4. 点图标即可执行。`Esc`、点圆盘正中心、或点屏幕上任何别的地方都能收起。

> **开箱是基础版**：首次运行会自动生成一份中性配置——记事本、计算器、下载文件夹、任务管理器、回收站。这些只是占位，换成你自己的就行（单击托盘图标打开设置）。
>
> Windows 可能提示"未知发布者"，这是没有数字签名的自编译程序都会遇到的情况，点「更多信息 → 仍要运行」。
>
> 单击右下角托盘图标即可打开设置窗（不用右键找菜单）。

**不写注册表、不装运行库、不联网。** 唯一会碰系统的地方是"开机自启"——勾了才写一条当前用户的启动项。

## 怎么用

<p align="center">
  <img src="assets/demo.gif" width="420" alt="按住右键拖动呼出圆盘，滑到格子整块亮起，松手执行">
</p>

<p align="center"><sub>按住右键拖出来 → 圆盘淡入 → 滑到哪一格，哪一块扇形亮起 → 手一松就执行</sub></p>

**圆盘布局**：外圈 8 格（slot 0–7）、内圈 8 格（slot 8–15），两条圆弧 + 8 条半径线切成 16 格，内外圈径向对齐。格位在「圆盘布局」里用鼠标拖，拖到已有图标上就是互换；拖回正中间 = 恢复自动排布。

**两种呼出方式**

| 方式 | 操作 | 默认 |
| --- | --- | --- |
| 键盘 | 按热键，圆盘出现在鼠标旁 | 开启（`Ctrl+Alt+Space`） |
| 鼠标手势 | 按住右键拖出十几像素 → 圆盘在按下点弹出 → 不松手移到目标格 → **松手即执行** | 关闭 |

鼠标手势需要挂一个全局鼠标钩子，所以默认关闭，去设置窗左下角「鼠标呼出：」里选「按住右键拖动」或「按住中键拖动」。这个钩子**只读不拦**：只观察你在按什么、拖到哪儿，不吞事件、不伪造点击，所以开着也不影响正常的右键菜单和拖拽。

> 手势执行**快捷键类**动作时（如浏览器里 `Ctrl+W` 关标签），松手那一下下层窗口仍会先弹出右键菜单、把要发的键吃掉。程序的做法是等 80 ms 让菜单弹出来，补一个 `Esc` 关掉它，再发真正的快捷键——菜单会闪一下，属正常现象。之所以不在钩子里吞掉「松开」，是因为那样会让 Windows 认为按键一直按着，左键会全部失效（v1.2.1 踩过这个坑，v1.2.2 已退回「只读不拦」并加了状态守护）。

**选中反馈**：鼠标压到哪一格，那一整块扇形窗格整块亮起来（外沿带一道发光弧），不用对准图标正中间——整格都算选中。

**其它**

- 圆盘开着时按数字键 `1`–`9` 可直接触发对应位置的按钮
- 面板之间可以复制/粘贴按钮（`Ctrl+C` / `Ctrl+V`），同一个动作不用在两个面板里各配一遍
- 「常用动作…」里备了 30 多个现成动作模板（任务管理器、显示桌面、截屏、打开回收站、Excel 自动求和……），全在本机直接跑

## 面板怎么跟着窗口变

每个面板有一行「匹配的程序（进程名）」，判断从上到下，命中即停：

0. **鼠标正指着任务栏（含托盘）→ 通用**。这条最优先，哪怕前台是浏览器或 Excel。
1. 前台程序有专属面板 → 用它。
2. 前台程序没有专属面板 → 看鼠标位置：在桌面 → 桌面面板；停在其他有面板的程序上 → 它的面板；否则通用。
3. 取不到鼠标位置 → 通用。

这条链路的意义是：**新装的软件不需要改任何代码**。想给它专属面板就在设置里建一个、填进程名；不建就自动走通用。常驻的悬浮球、壁纸、鼠标手势软件时不时会抢走前台，它们本身不该影响判断，所以"前台没面板"时一律看鼠标指哪儿。

自带的四个面板：桌面（`explorer`）、浏览器（`chrome/msedge/firefox/360se/QQBrowser`）、表格（`excel/et/wps`）、通用（兜底）。

不知道某个软件的进程名？设置里点「抓取当前窗口」，3 秒内切过去就自动填好。

## 配置与自定义

配置文件是 exe 同目录的 `config.json`，**全部内容都能在设置窗里改**，不用手写 JSON。仓库里的 [`config.sample.json`](config.sample.json) 是最小示例。

主要字段：

| 字段 | 说明 |
| --- | --- |
| `hotkey` | 呼出热键，如 `Ctrl+Alt+Space` |
| `startWithWindows` | 开机自启（写当前用户启动项，不需要管理员） |
| `labelMode` | `0` 一直显示名称，`1` 不写字、靠整格高亮 |
| `mouseGesture` | `0` 关闭，`1` 按住右键拖动，`2` 按住中键拖动 |
| `profiles[].process` | 进程名数组，留空 = 通用面板（兜底） |
| `profiles[].items[].type` | `app` / `keys` / `url` / `cmd` / `text` / `quicker` |
| `profiles[].items[].slot` | `0`–`7` 外圈，`8`–`15` 内圈，缺省或 `-1` 自动排布 |

图标存在 exe 同目录的 `icons\` 里，`config.json` 记的是相对路径，整个文件夹搬走也不会丢图标。

## 自己编译

不需要 Visual Studio、不需要 SDK、不需要 NuGet——用 Windows 自带的 .NET Framework 4.x 编译器就行。

```bat
build\build.bat
```

脚本做的事情：

```bat
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
  /nologo /noconfig /target:winexe /codepage:65001 /optimize+ /platform:anycpu
  /win32icon:assets\yibu.ico /out:一步.exe
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll
  /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll
  src\Program.cs
```

`/noconfig` 是必须的，否则 csc 会加载默认的 `csc.rsp` 并报 CS1703（重复引用同名程序集）。产物是个 200 多 KB 的单文件 winexe。

> exe 名字是中文「一步」；不喜欢可以直接改成 `yibu.exe`，程序不依赖自己的文件名。

## 项目结构

```
yibu/
├─ src/Program.cs          全部源码（单文件，约 5000 行，命名空间 QuickPanel）
├─ build/build.bat         编译脚本
├─ assets/yibu.ico         图标母版（16–128 八种尺寸，老式 DIB 帧）
├─ assets/demo.gif         交互演示动图
├─ assets/screenshot-*.png 截图
├─ .github/ISSUE_TEMPLATE/ Issue 模板
├─ config.sample.json      最小配置示例
├─ docs/                   使用手册与配置说明（中文）
├─ CONTRIBUTING.md         怎么编译、怎么改、别踩哪些坑
├─ LICENSE                 MIT
└─ CHANGELOG.md
```

## 技术说明

- **为什么是 C# 5**：`csc.exe` v4.0.30319 只支持 C# 5 语法。所以源码里没有字符串插值 `$""`、没有 `?.`、没有 `out var`、没有表达式体成员，但 `var` / lambda / LINQ / `unsafe` 都能用。
- **为什么单文件**：没有工程文件、没有外部依赖，一份 `Program.cs` 编译出一个 exe，方便审阅也方便改。
- **绘制**：整个圆盘是一整幅双缓冲表面，三条弧（外沿 / 两圈之间共用 / 内沿）+ 8 条半径线，`SmoothingMode.AntiAlias` + `PixelOffsetMode.HighQuality`。底图是静态共享位图，只在尺寸变化时重建，所以反复开关不涨内存。
- **弹窗不吃焦点**：呼出的窗口用 `WS_EX_NOACTIVATE`，不抢前台，因此不卡、松手执行也不用还焦点。
- **内存**：空闲工作集约 36 MB；第一次呼出后有一次性约 100 MB 的峰值（WinForms 首次做窗口合成与字体缓存的固定开销，只放一个空白窗体也一样），之后反复开关基本不涨。

## 已知限制

- **只支持 Windows**（.NET Framework 4.x，Win10/11 自带）。
- 每圈 8 格、共 16 格是固定设计，超过 16 个的按钮不显示，建议按场景拆面板。
- 全局热键可能被其它软件占用，改一个组合键即可。
- 鼠标手势与其它鼠标手势类软件（如 SpeedBall）可能都想接管右键拖动，两边任选一个改成中键即可。
- Quicker 动作属于"借用"：Quicker 是闭源商业软件，它的动作只能由 Quicker 本体执行，本程序替代不了。不装 Quicker 时，同样效果用「发送快捷键 / 执行命令 / 打开网址」都能做。

## 参与贡献

想改两行自己用、或者提个 PR，都欢迎。门槛很低：一个源文件、一个 bat，不用装任何东西。

改之前请看一眼 [CONTRIBUTING.md](CONTRIBUTING.md)，里面写了三件必须知道的事：

- 编译器只支持 **C# 5**，字符串插值、`?.`、`out var` 都用不了
- 低级鼠标钩子**只读不拦**（曾经吞事件的写法导致过整机鼠标失灵）
- 编译前要先退出正在运行的一步，否则报 CS0016

## License

[MIT](LICENSE)
