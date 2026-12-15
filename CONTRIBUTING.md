# 参与贡献

这个项目的门槛刻意设得很低：**一个源文件、一个编译脚本、不需要装任何东西**。你可以直接改、直接编、直接跑。

## 环境要求

- Windows 10 / 11
- 系统自带的 .NET Framework 4.x（Win10/11 默认就有，不用装）

不需要 Visual Studio、不需要 .NET SDK、不需要 NuGet。编译器就用 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`。

## 编译

```bat
build\build.bat
```

或者在命令行里跑等价的一条：

```bat
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe ^
  /nologo /noconfig /target:winexe /codepage:65001 /optimize+ /platform:anycpu ^
  /win32icon:assets\yibu.ico /out:一步.exe ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll ^
  /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll ^
  src\Program.cs
```

两个必须注意的地方：

- **`/noconfig` 不能省**。省了 csc 会加载默认的 `csc.rsp`，报 CS1703（重复引用同名程序集）。
- **exe 被占用时会报 CS0016**。先退出正在运行的一步（托盘右键 → 退出），再编译。

## 语言版本：只有 C# 5

这是最容易踩的坑。`csc.exe` v4.0.30319 **只支持 C# 5**，所以这些写法编译不过：

| 不能用 | 改成 |
| --- | --- |
| 字符串插值 `$"{x}"` | `"..." + x` 或 `string.Format` |
| 空条件运算符 `a?.b` | `if (a != null) a.b` |
| `out var x` | 先声明再 `out x` |
| 表达式体成员 `int X => 1;` | 完整属性/方法体 |
| 自动属性初始化 `int X { get; set; } = 1;` | 构造函数里赋值 |
| `nameof(x)` | 直接写字符串 |
| 元组 `(int, int)` | 自己写个小结构体或分开两个变量 |

可以用的：`var`、lambda、`delegate`、LINQ、字段初始化器、`unsafe`。

## 代码地图

全部在 `src/Program.cs`，命名空间 `QuickPanel`。按文件里的分节注释找：

| 位置 | 内容 |
| --- | --- |
| `Config` / `Profile` / `Item` | 配置模型，以及窗口匹配（`Match` / `ProcOk` / `TitleOk`） |
| `ConfigStore` | `config.json` 的读写、坏文件备份、`Defaults()` 内置示例 |
| `Neon` | 配色常量（青 / 品红 / 紫、扫描线、底色） |
| `IconStore` | 图标提取与缓存（`icons\` 目录） |
| `Native` | 所有 P/Invoke：热键、取窗口、类名、桌面判定、低级鼠标钩子 |
| `ItemButton` | 单个格子的绘制（图标 + 名称） |
| `RadialPanel` | 圆盘本体：布局、绘制、命中、淡入、引导线、扇形高亮、执行 |
| `MouseGesture` | 鼠标手势的钩子（接管触发键的 down/move/up） |
| `LauncherApp` | 主流程：面板归属判断 `PickProfile`、呼出、托盘、设置窗入口 |
| `SettingsForm` / `WheelEditorForm` / `ItemDialog` / `ProfileDialog` / `TemplateForm` | 设置界面与各个对话框 |

## 改代码时请守住的东西

这些不是风格偏好，是踩过坑之后定下来的：

1. **低级鼠标钩子里动事件，必须同时满足三条，缺一条就会把整机鼠标搞死。**

   钩子现在会接管触发键的 down / move / up：按下就不发给下层窗口（这样拖动呼出圆盘时不会弹右键菜单），原地点一下时再用 `mouse_event` 把这一下点击完整补发回去（这样右键菜单照常弹）。

   必须守住的三条：

   - **down 和 up 要一起吞，不能只吞 up。** 早期版本只吞 up，结果 `GetAsyncKeyState(VK_RBUTTON)` 永远停在"按下"，Windows 认为右键一直按着，左键点任何东西都不再生效——整台机器的鼠标像坏了一样。
   - **补发出去的事件必须被认出来并放行。** 判 `MSLLHOOKSTRUCT.flags & LLMHF_INJECTED`，命中就 `CallNextHookEx`。少了这条会自己触发自己、无限递归。
   - **再加两道冗余保险**：补发期间置 `Injecting` 标记、同线程重入深度超过 2 层直接放行。前两道万一都失灵，这一道还能兜住。

   另外 `GuardTick` 会每 500 ms 检查一次按键状态，发现"我们没在等松手、系统却说按键还按着"并持续 1.2 秒，就自动补发一次松开。改钩子时别把这层拆掉。

2. **圆盘绘制不要用 `Region` 裁圆、不要用子控件做透明。** 现在是一整幅双缓冲表面画出来的。
3. **底图 `bgShared` 是静态共享位图。** 只在尺寸变化时重建；`HidePanel` / `Dispose` 里只能把它置 `null`，**不能 Dispose**。
4. **所有 Form 都要显式 `AutoScaleMode = None`**，尺寸自己用 `Dpi.Px()` 换算，否则 150% 缩放下会错位。
5. **呼出的窗口走 `WS_EX_NOACTIVATE`**，这是"不抢前台、松手即执行"的基础，别改成 `Activate`。
6. **图标文件禁用 PNG 压缩帧的 ico。** 用老式 DIB 帧（16/20/24/32/40/48/64/128），PNG 帧会让 .NET 画成彩色噪点。

## 提 PR

1. 先开个 Issue 说一下要改什么，避免白做。
2. Fork → 建分支 → 改 → 本地编译跑一遍。
3. 顺便确认 `git status` 里**没有** `config.json`、`icons\`、`*.log`、`*.exe`——这些都在 `.gitignore` 里，但本地生成的文件容易误提交。
4. PR 里写清楚：改了什么、为什么、怎么验证的（最好附一张截图）。

改动涉及界面的话，截图要带上你的缩放比例（100% / 150% 下表现可能不同）。

## 调试技巧

- **`呼出记录.log`**：和 exe 同目录，每次呼出都会记一行，包含前台程序、鼠标下的窗口与类名、判定依据、最终命中的面板。排查"面板不对"基本靠它。
- **托盘右键 →「当前窗口是哪个程序（配置用）」**：气泡会直接告诉你判定结果。
- **想单独测某个界面**：不用改主程序，写一个带 `Main` 的临时 cs 文件，用 `/main:QuickPanel.你的类` 编译它 + `Program.cs`，就能在不启动托盘的情况下把窗体或圆盘渲染成 PNG（`DrawToBitmap`）。
