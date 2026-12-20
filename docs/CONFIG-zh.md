# config.json 字段说明

配置文件与 exe 同目录，UTF-8 编码。**所有内容都能在设置窗里改**，手改只是给批量编辑用（设置窗左下角「高级：直接编辑 config.json」会打开它）。

最简示例见仓库根目录的 [`config.sample.json`](../config.sample.json)。

## 顶层

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `hotkey` | string | 呼出热键，写作 `Ctrl+Alt+Space` / `Ctrl+0` / `Win+Alt+Q` 这样；留空则不注册 |
| `startWithWindows` | bool | 开机自启。写当前用户的启动项，不需要管理员权限 |
| `labelMode` | int | `0` 圆盘上一直显示名称；`1` 不写字，鼠标压到哪一格就整块高亮那一格 |
| `mouseGesture` | int | `0` 关闭；`1` 按住右键拖动呼出；`2` 按住中键拖动呼出 |
| `profiles` | array | 面板数组，见下 |

## profiles[]

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `name` | string | 面板名，显示在圆盘正中间 |
| `process` | string[] | 匹配的进程名（不带 `.exe`，不区分大小写）。**留空 = 通用面板**，兜底用 |
| `title` | string[] | 可选的窗口标题关键词，进一步收紧匹配，一般留空 |
| `items` | array | 这个面板里的按钮，最多 16 个 |

多个面板都能匹配时，按数组顺序靠上的优先。所以「通用」要放在最后。

## items[]

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `icon` | string | 字符图标：一个 emoji 或一个字。没有真图标时用它 |
| `label` | string | 名称，也用于圆盘上的文字和列表显示 |
| `type` | string | 动作类型，见下表 |
| `target` | string | 动作主体：程序路径 / 快捷键 / 网址 / 命令行 / 文字 / Quicker 动作标识 |
| `args` | string | 仅 `app` 用，传给程序的参数，例如 `shell:Downloads` |
| `slot` | int | 格位：`0`–`7` 外圈，`8`–`15` 内圈；缺省或 `-1` 表示自动排布 |
| `iconPng` | string | 真图标相对路径，如 `icons\notepad.png`。相对 exe 所在目录 |
| `iconManual` | bool | `true` 表示"用户手填的字符图标为准"，不再用 `iconPng` 覆盖 |

### type 取值

| 值 | 含义 | target 写法 |
| --- | --- | --- |
| `app` | 启动程序或打开文件夹 | `C:\Program Files\App\app.exe`、`notepad.exe`、`explorer.exe` + `args: shell:Downloads` |
| `keys` | 发送快捷键 | `Ctrl+T`、`Win+V`；连按用 `\|` 分隔：`Ctrl+L \| Ctrl+C` |
| `url` | 用默认浏览器打开网址 | `https://example.com` |
| `cmd` | 静默执行一条命令（不弹黑窗） | `explorer.exe shell:RecycleBinFolder` |
| `text` | 把一段文字粘贴到当前窗口 | 要粘贴的原文 |
| `snippets` | 弹出「常用话术」窗口，按分类挑一条复制粘贴 | 留空；话术在设置窗「管理常用话术」里维护 |
| `quicker` | 调用 Quicker 动作（需装 Quicker） | 动作 ID / 动作名称 / 动作库链接 |

## 常用话术（snippets.json）

话术独立存在程序同目录的 `snippets.json`，不和圆盘配置混在一起。用到弹窗时才读，关掉即释放，不驻留、不建数据库。结构：

```jsonc
{
  "groups": [
    {
      "name": "售前咨询",
      "entries": [
        { "title": "发货时间", "body": "亲，下单后 48 小时内安排发货……" }
      ]
    }
  ]
}
```

- 圆盘上放一个 `type: "snippets"` 的入口格子即可；点进去按顶部标签页分类，单击一条就复制并粘回原窗口。
- 增删改分类和话术在「设置 → 💬 管理常用话术」里操作，保存后写入 `snippets.json`。

## slot 与圆盘几何

- 每圈固定 8 格，共 16 格。`0` 从正上方（12 点方向）开始，顺时针排到 `7`；`8` 是内圈正上方，顺时针到 `15`。
- 自动排布规则：8 个以内一半外圈一半内圈；超过 8 个则外圈先放满，剩下的进内圈。
- 位置一旦被手动拖动过就写进 `slot`，以后不再自动计算。想恢复自动：在「圆盘布局」里把图标拖回正中间的圆心。
- 超过 16 个的按钮不显示，建议按场景拆成多个面板。

## 图标文件

`icons\` 目录下的 png 就是真图标，文件名由程序自动生成（同名不同内容会加序号）。把整个文件夹连同 `config.json` 一起搬走，图标不会丢。

## 附：常见手填示例

```jsonc
// 打开下载文件夹
{ "icon": "📁", "label": "下载", "type": "app", "target": "explorer.exe", "args": "shell:Downloads" }

// 打开回收站
{ "icon": "♻️", "label": "回收站", "type": "cmd", "target": "explorer.exe shell:RecycleBinFolder" }

// 连按两下的快捷键
{ "icon": "🔍", "label": "选中并复制", "type": "keys", "target": "Ctrl+L | Ctrl+C" }

// 粘贴一段固定文字
{ "icon": "✍️", "label": "签名", "type": "text", "target": "—— 此致\n敬礼" }

// 常用话术入口（弹窗按分类挑话术）
{ "icon": "💬", "label": "常用话术", "type": "snippets", "target": "" }
```
