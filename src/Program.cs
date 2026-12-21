// =====================================================================
//  一步 QuickPanel —— 轻量级「随窗口变化」的圆形快捷启动器
//  单文件 C#，依赖 Windows 自带的 .NET Framework 4.x，无需安装任何东西
//  编译方式见同目录 编译.bat
// =====================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Web.Script.Serialization;

// 这些会显示在 exe 的右键「属性 → 详细信息」里，也决定任务管理器里的名字
[assembly: System.Reflection.AssemblyTitle("一步")]
[assembly: System.Reflection.AssemblyProduct("一步")]
[assembly: System.Reflection.AssemblyDescription("一步 · 轻量圆形快捷面板")]
[assembly: System.Reflection.AssemblyCompany("一步")]
[assembly: System.Reflection.AssemblyVersion("1.3.1.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.3.1.0")]

namespace QuickPanel
{
    // ========================= 数据模型 =========================
    public class Item
    {
        public string Icon = "";
        public string Label = "";
        public string Type = "app";   // app | keys | url | cmd | text | quicker
        public string Target = "";
        public string Args = "";
        public int Slot = -1;         // -1 = 自动排；0~7 外圈格位，8~15 内圈格位
        public string IconPng = "";   // icons\xxx.png，真图标图；空则用 Icon 那个字符
        // 用户自己定过图标（多半是打了个字符/emoji）。有这个标记就别再自动拿程序图标把它盖掉，
        // 否则"改成 emoji 保存后又变回程序图标"，看着就是改了不生效。
        public bool IconManual = false;

        public bool IsApp { get { return Type == "app"; } }

        public string TypeName
        {
            get
            {
                switch (Type)
                {
                    case "app": return "应用";
                    case "keys": return "快捷键";
                    case "url": return "网址";
                    case "cmd": return "命令";
                    case "text": return "文字";
                    case "quicker": return "Quicker";
                    case "ocr": return "截图取字";
                    case "ocrt": return "截图转表格";
                    case "stamp": return "时间戳";
                    case "b64": return "Base64";
                    case "urlc": return "URL 编解码";
                    case "hash": return "文件哈希";
                    case "topmost": return "窗口置顶";
                    case "imgzip": return "图片压缩";
                    case "snippets": return "常用话术";
                }
                return Type;
            }
        }

        public string ContentForList()
        {
            if (Args.Length > 0) return Target + "  " + Args;
            return Target;
        }
    }

    // ========================= 常用话术（客服固定回复模板） =========================
    // 话术独立存 snippets.json，不和圆盘配置混在一起：弹窗用到才读，用完即释放，不常驻、不建数据库。
    public class SnippetEntry
    {
        public string Title = "";   // 列表上显示的短标题
        public string Body = "";    // 点一下复制并粘贴出去的原文（可含换行）
    }

    public class SnippetGroup
    {
        public string Name = "";
        public List<SnippetEntry> Entries = new List<SnippetEntry>();
    }

    public class SnippetBook
    {
        public List<SnippetGroup> Groups = new List<SnippetGroup>();
    }

    public class Profile
    {
        public string Name = "未命名";
        public List<string> Process = new List<string>();
        public List<string> Title = new List<string>();
        public List<Item> Items = new List<Item>();

        public string RuleText()
        {
            if (Process.Count == 0 && Title.Count == 0) return "通用";
            if (Process.Count == 0) return "标题匹配";
            List<string> show = Process.GetRange(0, Math.Min(3, Process.Count));
            string s = string.Join(", ", show.ToArray());
            if (Process.Count > 3) s += " 等" + Process.Count + "个";
            return s;
        }
    }

    public class Config
    {
        public string Hotkey = "Ctrl+Alt+Space";
        public bool StartWithWindows = false;
        // 圆盘上的名称怎么显示：0 = 一直显示，1 = 鼠标移上去才显示，2 = 不显示
        public int LabelMode = 1;
        // 鼠标呼出方式：0 = 关闭（只用快捷键），1 = 按住右键拖动，2 = 按住中键拖动
        // 注意：默认是关闭。这个功能要挂全局鼠标钩子，先让用户自己到设置里打开，
        // 万一有人装了别的手势软件，也不会互相打架。
        public int MouseGesture = 0;
        public List<Profile> Profiles = new List<Profile>();

        public Profile Match(string proc, string title)
        {
            Profile fallback = null;
            foreach (Profile p in Profiles)
            {
                if (p.Process.Count == 0 && p.Title.Count == 0)
                {
                    if (fallback == null) fallback = p;
                    continue;
                }
                if (!ProcOk(p, proc)) continue;
                if (!TitleOk(p, title)) continue;
                return p;
            }
            return fallback;
        }

        // 只认"有匹配规则且真的命中"的面板；命中不了返回 null（不拿通用兜底）
        public Profile MatchStrict(string proc, string title)
        {
            foreach (Profile p in Profiles)
            {
                if (p.Process.Count == 0 && p.Title.Count == 0) continue;
                if (!ProcOk(p, proc)) continue;
                if (!TitleOk(p, title)) continue;
                return p;
            }
            return null;
        }

        static bool ProcOk(Profile p, string proc)
        {
            if (p.Process.Count == 0) return true;
            if (string.IsNullOrEmpty(proc)) return false;
            foreach (string x in p.Process)
            {
                string n = x.Trim();
                if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
                if (string.Equals(n, proc, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        static bool TitleOk(Profile p, string title)
        {
            if (p.Title.Count == 0) return true;
            if (string.IsNullOrEmpty(title)) return false;
            foreach (string x in p.Title)
                if (title.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }
    }

    // ========================= 配置文件读写 =========================
    public static class ConfigStore
    {
        public static Config Load(string path, out string error)
        {
            error = null;
            if (!File.Exists(path)) return Defaults();
            try
            {
                string text = File.ReadAllText(path, Encoding.UTF8);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                object root = ser.DeserializeObject(text);
                Dictionary<string, object> d = root as Dictionary<string, object>;
                if (d == null) { error = "配置文件内容为空"; return Defaults(); }

                Config c = new Config();
                c.Hotkey = GetStr(d, "hotkey", c.Hotkey);
                c.StartWithWindows = GetBool(d, "startWithWindows", false);
                c.LabelMode = GetInt(d, "labelMode", 1);
                if (c.LabelMode < 0 || c.LabelMode > 2) c.LabelMode = 1;
                c.MouseGesture = GetInt(d, "mouseGesture", 0);
                if (c.MouseGesture < 0 || c.MouseGesture > 2) c.MouseGesture = 0;

                object[] arr = GetArr(d, "profiles");
                if (arr != null)
                {
                    foreach (object o in arr)
                    {
                        Dictionary<string, object> pd = o as Dictionary<string, object>;
                        if (pd == null) continue;
                        Profile p = new Profile();
                        p.Name = GetStr(pd, "name", "未命名");
                        p.Process = GetStrList(pd, "process");
                        p.Title = GetStrList(pd, "title");
                        object[] items = GetArr(pd, "items");
                        if (items != null)
                        {
                            foreach (object io in items)
                            {
                                Dictionary<string, object> id = io as Dictionary<string, object>;
                                if (id == null) continue;
                                Item it = new Item();
                                it.Icon = GetStr(id, "icon", "");
                                it.Label = GetStr(id, "label", "");
                                it.Type = GetStr(id, "type", "app").Trim().ToLowerInvariant();
                                it.Target = GetStr(id, "target", "");
                                it.Args = GetStr(id, "args", "");
                                it.Slot = GetInt(id, "slot", -1);
                                if (it.Slot < 0 || it.Slot > 15) it.Slot = -1;
                                it.IconPng = GetStr(id, "iconPng", "");
                                it.IconManual = GetBool(id, "iconManual", false);
                                if (it.Label.Length == 0 && it.Target.Length == 0) continue;
                                if (it.Label.Length == 0) it.Label = ShortName(it.Target);
                                p.Items.Add(it);
                            }
                        }
                        c.Profiles.Add(p);
                    }
                }
                if (c.Profiles.Count == 0) return Defaults();
                return c;
            }
            catch (Exception ex)
            {
                // 读坏了的配置文件先留个备份，别让后面的保存把它覆盖掉
                try
                {
                    string bak = path + ".坏文件备份";
                    if (!File.Exists(bak)) File.Copy(path, bak, true);
                }
                catch { }
                error = ex.GetType().Name + "：" + ex.Message;
                return Defaults();
            }
        }

        static string ShortName(string t)
        {
            try
            {
                string s = t.Replace('/', '\\');
                int i = s.LastIndexOf('\\');
                if (i >= 0) s = s.Substring(i + 1);
                if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
                return s;
            }
            catch { return t; }
        }

        public static void Save(string path, Config c)
        {
            File.WriteAllText(path, ToJson(c), new UTF8Encoding(false));
        }

        public static string ToJson(Config c)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\r\n");
            sb.Append("  \"hotkey\": "); WStr(sb, c.Hotkey); sb.Append(",\r\n");
            sb.Append("  \"startWithWindows\": ").Append(c.StartWithWindows ? "true" : "false").Append(",\r\n");
            sb.Append("  \"labelMode\": ").Append(c.LabelMode).Append(",\r\n");
            sb.Append("  \"mouseGesture\": ").Append(c.MouseGesture).Append(",\r\n");
            sb.Append("  \"profiles\": [\r\n");
            for (int i = 0; i < c.Profiles.Count; i++)
            {
                Profile p = c.Profiles[i];
                sb.Append("    {\r\n");
                sb.Append("      \"name\": "); WStr(sb, p.Name); sb.Append(",\r\n");
                sb.Append("      \"process\": "); WStrArray(sb, p.Process); sb.Append(",\r\n");
                if (p.Title.Count > 0) { sb.Append("      \"title\": "); WStrArray(sb, p.Title); sb.Append(",\r\n"); }
                sb.Append("      \"items\": [\r\n");
                for (int j = 0; j < p.Items.Count; j++)
                {
                    Item it = p.Items[j];
                    sb.Append("        { ");
                    sb.Append("\"icon\": "); WStr(sb, it.Icon); sb.Append(", ");
                    sb.Append("\"label\": "); WStr(sb, it.Label); sb.Append(", ");
                    sb.Append("\"type\": "); WStr(sb, it.Type); sb.Append(", ");
                    sb.Append("\"target\": "); WStr(sb, it.Target);
                    if (!string.IsNullOrEmpty(it.Args)) { sb.Append(", \"args\": "); WStr(sb, it.Args); }
                    if (it.Slot >= 0) sb.Append(", \"slot\": ").Append(it.Slot);
                    if (!string.IsNullOrEmpty(it.IconPng)) { sb.Append(", \"iconPng\": "); WStr(sb, it.IconPng); }
                    if (it.IconManual) sb.Append(", \"iconManual\": true");
                    sb.Append(" }").Append(j < p.Items.Count - 1 ? "," : "").Append("\r\n");
                }
                sb.Append("      ]\r\n");
                sb.Append("    }").Append(i < c.Profiles.Count - 1 ? "," : "").Append("\r\n");
            }
            sb.Append("  ]\r\n");
            sb.Append("}\r\n");
            return sb.ToString();
        }

        static void WStrArray(StringBuilder sb, List<string> list)
        {
            sb.Append('[');
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                WStr(sb, list[i]);
            }
            sb.Append(']');
        }

        static void WStr(StringBuilder sb, string s)
        {
            if (s == null) s = "";
            sb.Append('"');
            foreach (char ch in s)
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < ' ') sb.Append("\\u").Append(((int)ch).ToString("x4"));
                        else sb.Append(ch);
                        break;
                }
            }
            sb.Append('"');
        }

        static string GetStr(Dictionary<string, object> d, string key, string def)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return Convert.ToString(v);
            return def;
        }

        static int GetInt(Dictionary<string, object> d, string key, int def)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                try { return Convert.ToInt32(v); }
                catch { return def; }
            }
            return def;
        }

        static bool GetBool(Dictionary<string, object> d, string key, bool def)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                if (v is bool) return (bool)v;
                string s = Convert.ToString(v).Trim().ToLowerInvariant();
                if (s == "true" || s == "1" || s == "yes") return true;
                if (s == "false" || s == "0" || s == "no") return false;
            }
            return def;
        }

        static object[] GetArr(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return null;
            object[] a = v as object[];
            if (a != null) return a;
            return new object[] { v };
        }

        static List<string> GetStrList(Dictionary<string, object> d, string key)
        {
            List<string> list = new List<string>();
            object[] arr = GetArr(d, key);
            if (arr != null)
            {
                foreach (object o in arr)
                {
                    if (o == null) continue;
                    string s = Convert.ToString(o).Trim();
                    if (s.Length > 0) list.Add(s);
                }
            }
            return list;
        }

        // ---------- 内置示例（仅第一次运行用） ----------
        public static Config Defaults()
        {
            Config c = new Config();
            c.Hotkey = "Ctrl+Alt+Space";
            c.StartWithWindows = false;

            Profile desk = new Profile();
            desk.Name = "桌面";
            desk.Process.Add("explorer");
            desk.Items.Add(It("🧾", "记事本", "app", "notepad.exe", ""));
            desk.Items.Add(It("🧮", "计算器", "app", "calc.exe", ""));
            desk.Items.Add(It("📁", "下载文件夹", "app", "explorer.exe", "shell:Downloads"));
            desk.Items.Add(It("🖥️", "任务管理器", "keys", "Ctrl+Shift+Esc", ""));
            desk.Items.Add(It("♻️", "回收站", "cmd", "explorer.exe shell:RecycleBinFolder", ""));
            desk.Items.Add(It("🧰", "程序目录", "app", "explorer.exe", AppDomain.CurrentDomain.BaseDirectory));
            c.Profiles.Add(desk);

            Profile web = new Profile();
            web.Name = "浏览器";
            web.Process.Add("chrome");
            web.Process.Add("msedge");
            web.Process.Add("firefox");
            web.Process.Add("360se");
            web.Process.Add("QQBrowser");
            web.Items.Add(It("➕", "新标签", "keys", "Ctrl+T", ""));
            web.Items.Add(It("📋", "复制网址", "keys", "Ctrl+L | Ctrl+C", ""));
            web.Items.Add(It("❌", "关标签", "keys", "Ctrl+W", ""));
            web.Items.Add(It("🔄", "刷新", "keys", "Ctrl+R", ""));
            web.Items.Add(It("🕶️", "无痕窗口", "keys", "Ctrl+Shift+N", ""));
            web.Items.Add(It("🔧", "开发者工具", "keys", "F12", ""));
            c.Profiles.Add(web);

            Profile sheet = new Profile();
            sheet.Name = "表格";
            sheet.Process.Add("excel");
            sheet.Process.Add("et");
            sheet.Process.Add("wps");
            sheet.Items.Add(It("➕", "自动求和", "keys", "Alt+=", ""));
            sheet.Items.Add(It("📅", "今天日期", "keys", "Ctrl+;", ""));
            sheet.Items.Add(It("🔢", "千分位", "keys", "Ctrl+Shift+1", ""));
            sheet.Items.Add(It("💲", "绝对引用", "keys", "F4", ""));
            sheet.Items.Add(It("📑", "新工作表", "keys", "Shift+F11", ""));
            sheet.Items.Add(It("🧹", "清内容", "keys", "Delete", ""));
            c.Profiles.Add(sheet);

            Profile any = new Profile();
            any.Name = "通用";
            any.Items.Add(It("🧾", "记事本", "app", "notepad.exe", ""));
            any.Items.Add(It("🧮", "计算器", "app", "calc.exe", ""));
            any.Items.Add(It("📁", "下载文件夹", "app", "explorer.exe", "shell:Downloads"));
            any.Items.Add(It("🖥️", "任务管理器", "keys", "Ctrl+Shift+Esc", ""));
            any.Items.Add(It("♻️", "回收站", "cmd", "explorer.exe shell:RecycleBinFolder", ""));
            any.Items.Add(It("💬", "常用话术", "snippets", "", ""));
            c.Profiles.Add(any);

            return c;
        }

        static Item It(string icon, string label, string type, string target, string args)
        {
            Item i = new Item();
            i.Icon = icon; i.Label = label; i.Type = type; i.Target = target; i.Args = args;
            return i;
        }
    }

    // ========================= 话术文件读写（snippets.json） =========================
    public static class SnippetStore
    {
        public static string FilePath()
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "snippets.json");
        }

        public static SnippetBook Load(string path)
        {
            SnippetBook book = new SnippetBook();
            try
            {
                if (!File.Exists(path)) return book;
                string text = File.ReadAllText(path, Encoding.UTF8);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                object root = ser.DeserializeObject(text);
                Dictionary<string, object> d = root as Dictionary<string, object>;
                object[] arr = d != null ? GetArr(d, "groups") : null;
                if (arr == null) return book;
                foreach (object og in arr)
                {
                    Dictionary<string, object> gd = og as Dictionary<string, object>;
                    if (gd == null) continue;
                    SnippetGroup g = new SnippetGroup();
                    g.Name = GetStr(gd, "name", "未分类");
                    object[] es = GetArr(gd, "entries");
                    if (es != null)
                    {
                        foreach (object oe in es)
                        {
                            Dictionary<string, object> ed = oe as Dictionary<string, object>;
                            if (ed == null) continue;
                            SnippetEntry e = new SnippetEntry();
                            e.Title = GetStr(ed, "title", "");
                            e.Body = GetStr(ed, "body", "");
                            if (e.Title.Length == 0 && e.Body.Length == 0) continue;
                            g.Entries.Add(e);
                        }
                    }
                    book.Groups.Add(g);
                }
            }
            catch { /* 读坏了就当空话术，不影响主程序 */ }
            return book;
        }

        public static void Save(string path, SnippetBook book)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\r\n  \"groups\": [");
            if (book.Groups.Count == 0) { sb.Append("]\r\n}\r\n"); File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false)); return; }
            sb.Append("\r\n");
            for (int i = 0; i < book.Groups.Count; i++)
            {
                SnippetGroup g = book.Groups[i];
                sb.Append("    {\r\n      \"name\": "); WStr(sb, g.Name); sb.Append(",\r\n      \"entries\": [");
                if (g.Entries.Count > 0) sb.Append("\r\n");
                for (int j = 0; j < g.Entries.Count; j++)
                {
                    SnippetEntry e = g.Entries[j];
                    sb.Append("        { \"title\": "); WStr(sb, e.Title); sb.Append(", \"body\": "); WStr(sb, e.Body); sb.Append(" }");
                    if (j < g.Entries.Count - 1) sb.Append(",");
                    sb.Append("\r\n");
                }
                if (g.Entries.Count > 0) sb.Append("      ");
                sb.Append("] }\r\n");
                if (i < book.Groups.Count - 1) sb.Append("    ,\r\n");
            }
            sb.Append("  ]\r\n}\r\n");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        static string GetStr(Dictionary<string, object> d, string key, string def)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return Convert.ToString(v);
            return def;
        }

        static object[] GetArr(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return null;
            object[] a = v as object[];
            if (a != null) return a;
            return new object[] { v };
        }

        static void WStr(StringBuilder sb, string s)
        {
            if (s == null) s = "";
            sb.Append('"');
            foreach (char ch in s)
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < ' ') sb.Append("\\u").Append(((int)ch).ToString("x4"));
                        else sb.Append(ch);
                        break;
                }
            }
            sb.Append('"');
        }
    }

    // ========================= Quicker 桥接 =========================
    public static class QuickerBridge
    {
        static string cachedStarter;

        public static string Starter()
        {
            if (!string.IsNullOrEmpty(cachedStarter)) return cachedStarter;

            List<string> cands = new List<string>();
            try
            {
                cands.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Quicker\QuickerStarter.exe"));
                cands.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Quicker\QuickerStarter.exe"));
            }
            catch { }
            cands.Add(@"C:\Program Files\Quicker\QuickerStarter.exe");
            cands.Add(@"C:\Program Files (x86)\Quicker\QuickerStarter.exe");
            cands.Add(@"D:\Program Files\Quicker\QuickerStarter.exe");
            cands.Add(@"D:\Quicker\QuickerStarter.exe");

            foreach (string c in cands)
            {
                try { if (File.Exists(c)) { cachedStarter = c; return c; } }
                catch { }
            }

            // 注册表 quicker: 协议
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"quicker\shell\open\command"))
                {
                    if (k != null)
                    {
                        string cmd = Convert.ToString(k.GetValue(""));
                        if (!string.IsNullOrEmpty(cmd))
                        {
                            string p = cmd.Trim();
                            if (p.StartsWith("\""))
                            {
                                int e = p.IndexOf('"', 1);
                                if (e > 1) p = p.Substring(1, e - 1);
                            }
                            else
                            {
                                int sp = p.IndexOf(' ');
                                if (sp > 0) p = p.Substring(0, sp);
                            }
                            if (File.Exists(p)) { cachedStarter = p; return p; }
                        }
                    }
                }
            }
            catch { }

            // 已经在运行的进程
            try
            {
                foreach (Process p in Process.GetProcessesByName("QuickerStarter"))
                {
                    try
                    {
                        string path = p.MainModule.FileName;
                        if (File.Exists(path)) { cachedStarter = path; return path; }
                    }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
            }
            catch { }

            return null;
        }

        public static bool Installed { get { return Starter() != null; } }

        // Quicker 本体是否在跑（Starter 是另一个进程，不算）
        public static bool Running()
        {
            try { return Process.GetProcessesByName("Quicker").Length > 0; }
            catch { return false; }
        }

        // 把用户填的各种写法统一成「动作标识」
        public static string Normalize(string input, out string param)
        {
            param = "";
            string s = (input == null ? "" : input).Trim();
            if (s.Length == 0) return "";
            s = s.Trim('"');

            const string pre = "quicker:runaction:";
            if (s.StartsWith(pre, StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(pre.Length).Trim();
                int q = s.IndexOf('?');
                if (q >= 0)
                {
                    param = s.Substring(q + 1).Trim();
                    s = s.Substring(0, q).Trim();
                }
                return s;
            }

            if (s.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                Match m = Regex.Match(s, "([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})");
                if (m.Success) return m.Groups[1].Value;
            }
            return s;
        }

        public static void Run(string target, string args)
        {
            string param;
            string id = Normalize(target, out param);
            if (id.Length == 0) throw new Exception("Quicker 动作标识是空的");

            string extra = (args == null ? "" : args.Trim());
            if (extra.Length == 0) extra = param;

            string starter = Starter();
            if (starter == null)
                throw new Exception(
                    "这台电脑上没有装 Quicker，所以这条 Quicker 动作跑不了。\r\n" +
                    "Quicker 的动作是它自己的脚本，只能由 Quicker 本体执行，本程序替代不了。\r\n" +
                    "不装 Quicker 的话，同样的效果可以改用「发送快捷键 / 执行命令 / 打开网址」来做。");

            // Quicker 没在跑就先把它叫起来，省得每次手动开
            if (!Running())
            {
                try
                {
                    ProcessStartInfo boot = new ProcessStartInfo(starter);
                    boot.UseShellExecute = true;
                    boot.WorkingDirectory = Path.GetDirectoryName(starter);
                    Process.Start(boot);
                }
                catch { }
                for (int i = 0; i < 40 && !Running(); i++) System.Threading.Thread.Sleep(100);
            }

            {
                string a = "runaction:" + id;
                if (extra.Length > 0) a += " " + extra;
                ProcessStartInfo psi = new ProcessStartInfo(starter, a);
                psi.UseShellExecute = false;
                psi.WorkingDirectory = Path.GetDirectoryName(starter);
                Process.Start(psi);
            }
        }
    }

    // ========================= 图标仓库 =========================
    // 把 exe / lnk / ico / png 的图标抽出来，存成 icons\xxx.png，圆盘直接贴图。
    // 这样"加一个应用"就有它自己的真图标，而不是一个 emoji。
    public static class IconStore
    {
        static Dictionary<string, Image> cache = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);

        public static string Dir
        {
            get
            {
                string d = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "icons");
                try { if (!Directory.Exists(d)) Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }

        // 读一张已经存好的图标（相对 exe 目录），带内存缓存，找不到就返回 null
        public static Image Get(string rel)
        {
            if (string.IsNullOrEmpty(rel)) return null;
            Image img;
            if (cache.TryGetValue(rel, out img)) return img;
            try
            {
                string full = Path.IsPathRooted(rel) ? rel : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, rel);
                if (!File.Exists(full)) { cache[rel] = null; return null; }
                using (FileStream fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (Image tmp = Image.FromStream(fs))
                    img = new Bitmap(tmp);
                cache[rel] = img;
                return img;
            }
            catch { cache[rel] = null; return null; }
        }

        // 从任意文件抽图标（优先 64×64，退到系统关联图标）
        public static Bitmap Load(string file)
        {
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) return null;
            string ext = Path.GetExtension(file).ToLowerInvariant();

            if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif")
            {
                try
                {
                    using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                    using (Image tmp = Image.FromStream(fs))
                        return new Bitmap(tmp);
                }
                catch { return null; }
            }

            Bitmap big = LoadShellIcon(file, 64);
            if (big != null) return big;
            if (ext == ".ico")
            {
                try { using (Icon ic = new Icon(file, 64, 64)) return ic.ToBitmap(); }
                catch { }
            }
            try
            {
                using (Icon ic = Icon.ExtractAssociatedIcon(file)) if (ic != null) return ic.ToBitmap();
            }
            catch { }
            return null;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct SHFILEINFO
        {
            public IntPtr hIcon;
            public IntPtr iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SHGetFileInfo(string path, uint attrs, ref SHFILEINFO info, uint size, uint flags);
        [DllImport("user32.dll", EntryPoint = "PrivateExtractIconsW", CharSet = CharSet.Unicode)]
        static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] hicons, uint[] ids, uint count, uint flags);
        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr h);

        static Bitmap LoadShellIcon(string file, int size)
        {
            try
            {
                IntPtr[] hs = new IntPtr[1];
                uint[] ids = new uint[1];
                uint n = PrivateExtractIcons(file, 0, size, size, hs, ids, 1, 0);
                if (n > 0 && hs[0] != IntPtr.Zero)
                {
                    try
                    {
                        using (Icon ic = Icon.FromHandle(hs[0]))
                            return new Bitmap(ic.ToBitmap(), size, size);
                    }
                    finally { DestroyIcon(hs[0]); }
                }
            }
            catch { }
            return null;
        }

        // 存成 png，返回相对路径（icons\名字.png）。同名但内容不同会自动加序号
        public static string Save(Bitmap bmp, string hint)
        {
            if (bmp == null) return "";
            string name = SafeName(hint);
            if (name.Length == 0) name = "icon";
            try
            {
                string dir = Dir;
                string rel = @"icons\" + name + ".png";
                string full = Path.Combine(dir, name + ".png");
                int n = 1;
                while (File.Exists(full))
                {
                    if (File.Exists(full) && SameFile(full, bmp)) return rel;
                    if (n > 40) break;
                    rel = @"icons\" + name + "_" + n + ".png";
                    full = Path.Combine(dir, name + "_" + n + ".png");
                    n++;
                }
                using (Bitmap copy = new Bitmap(bmp))
                    copy.Save(full, System.Drawing.Imaging.ImageFormat.Png);
                cache.Remove(rel);
                return rel;
            }
            catch { return ""; }
        }

        // 同一个 exe 反复取图标时不必重复落盘：尺寸一样就认为一样
        static bool SameFile(string full, Bitmap bmp)
        {
            try
            {
                using (FileStream fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (Image tmp = Image.FromStream(fs))
                    return tmp.Width == bmp.Width && tmp.Height == bmp.Height;
            }
            catch { return false; }
        }

        static string SafeName(string s)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char c in (s == null ? "" : s))
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-') sb.Append(c);
                else if (c > 127) sb.Append(c);   // 中文留着，文件名允许
            }
            string r = sb.ToString();
            if (r.Length > 40) r = r.Substring(0, 40);
            return r;
        }

        // 把 "notepad.exe" 这种裸名字补成真实路径
        public static string ResolveExe(string target)
        {
            if (string.IsNullOrEmpty(target)) return null;
            string t = target.Trim();
            if (t.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) return null;
            if (t.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return null;

            // 可能是一整条命令行："notepad \"E:\x.json\"" → 取第一个词
            if (t.StartsWith("\""))
            {
                int e2 = t.IndexOf('"', 1);
                t = e2 > 1 ? t.Substring(1, e2 - 1) : t.Trim('"');
            }
            else
            {
                int sp = t.IndexOf(' ');
                if (sp > 0) t = t.Substring(0, sp);
            }

            try { if (File.Exists(t)) return t; } catch { }
            try
            {
                List<string> cands = new List<string>();
                cands.Add(t);
                if (Path.GetExtension(t).Length == 0) cands.Add(t + ".exe");
                foreach (string name in cands)
                {
                    string sys = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), name);
                    if (File.Exists(sys)) return sys;
                    string win = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), name);
                    if (File.Exists(win)) return win;
                }
            }
            catch { }
            return null;
        }
    }

    // ========================= 屏幕缩放 =========================
    public static class Dpi
    {
        public static float S = 1f;

        public static int Px(float v) { return (int)Math.Round(v * S); }

        public static void Init()
        {
            try { Native.SetProcessDPIAware(); }
            catch { }
            try { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) S = g.DpiX / 96f; }
            catch { S = 1f; }
            if (S < 0.75f) S = 0.75f;
            if (S > 3f) S = 3f;
        }
    }

    // ========================= Win32 =========================
    public static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

        // 深色标题栏（Win10 1809+），失败就保持系统默认
        public static void DarkTitle(IntPtr h)
        {
            try { int v = 1; DwmSetWindowAttribute(h, 20, ref v, 4); }
            catch { }
        }

        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;
        public const uint MOD_NOREPEAT = 0x4000;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        // ---- 窗口置顶用 ----
        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TOPMOST = 0x00000008;
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOACTIVATE = 0x0010;

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
            int X, int Y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowTextLength(IntPtr hWnd);
        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        // ---- 低级键盘钩子：录快捷键时用，能连 Win 键一起吃掉，系统不会弹出开始菜单/剪贴板 ----
        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr GetModuleHandle(string name);

        // 从 exe / ico 里按指定边长取图标（托盘用 16、任务栏用 32 这种）
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr LoadImage(IntPtr hinst, string name, uint type, int cx, int cy, uint fuLoad);
        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr hIcon);

        // 鼠标左键当前是否按着（0x8000 位表示按下）
        public static bool LeftButtonDown()
        {
            return (GetAsyncKeyState(0x01) & 0x8000) != 0;
        }

        // ---- 低级鼠标钩子：按住右键/中键拖动来呼出圆盘 ----
        public delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        public const int WH_MOUSE_LL = 14;
        // 这个事件是我们自己用 mouse_event 注入的（不是人手按出来的）。
        // 钩子里必须先认出它、直接放行，否则会自己触发自己、无限递归，整机鼠标就卡死了。
        public const uint LLMHF_INJECTED = 0x00000001;
        public const int WM_CANCELMODE = 0x001F;
        public const int WM_MOUSEMOVE = 0x0200;
        public const int WM_RBUTTONDOWN = 0x0204;
        public const int WM_RBUTTONUP = 0x0205;
        public const int WM_MBUTTONDOWN = 0x0207;
        public const int WM_MBUTTONUP = 0x0208;
        public const int WM_CAPTURECHANGED = 0x0215;

        // 鼠标捕获：手势呼出圆盘的那一刻把捕获抢过来，之后"松开"这条消息只会送到圆盘，
        // 桌面和浏览器就收不到这个 up，也就不会弹右键菜单了。
        // 这是唯一不会动到按键状态机的办法——真实松手事件系统照样收到，只是收件人换成了我们。
        [DllImport("user32.dll")]
        public static extern IntPtr SetCapture(IntPtr hWnd);
        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessageTimeout(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam,
            uint flags, uint timeout, out IntPtr result);
        public const uint SMTO_BLOCK = 0x0001;
        public const uint SMTO_ABORTIFHUNG = 0x0002;

        [DllImport("user32.dll")]
        public static extern bool ScreenToClient(IntPtr hWnd, ref POINT p);

        // 暂时禁用/恢复一个窗口。禁用期间它收不到鼠标消息，也就弹不出右键菜单。
        [DllImport("user32.dll")]
        public static extern bool EnableWindow(IntPtr hWnd, bool enable);

        [DllImport("user32.dll")]
        public static extern bool IsWindowEnabled(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr GetCapture();

        public const uint MOUSEEVENTF_MOVE = 0x0001;
        public const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        public const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        public const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        public const uint MOUSEEVENTF_MIDDLEUP = 0x0040;

        [DllImport("user32.dll")]
        public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

        // 把本进程的工作集还给系统（页会进 standby 队列，需要时再换回来）。
        // 目的只有一个：托盘里常驻的小工具不该在任务管理器里挂着一个大数字。
        [DllImport("psapi.dll")]
        public static extern bool EmptyWorkingSet(IntPtr hProcess);

        [DllImport("kernel32.dll")]
        public static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll")]
        public static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr min, IntPtr max);

        public static void TrimMemory()
        {
            try { EmptyWorkingSet(GetCurrentProcess()); } catch { }
            try { SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1)); } catch { }
        }

        // 补发一次完整的右键/中键点击（用在"按住了但没拖动"的情况，把这一下还给系统）。
        // 用 SendInput 而不是 mouse_event：SendInput 可以给事件带上 dwExtraInfo 记号，
        // 我们自己的钩子看到记号就直接放行，不会把自己发的点击再吞一遍。
        // 调用方保证在非钩子线程上调用（独立线程 + 25ms 延迟），避免卡住钩子。
        public static void SendInputClick(int mode)
        {
            uint downFlag = mode == 2 ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_RIGHTDOWN;
            uint upFlag = mode == 2 ? MOUSEEVENTF_MIDDLEUP : MOUSEEVENTF_RIGHTUP;
            IntPtr tag = new IntPtr(0x59494255);
            try
            {
                INPUT[] a = new INPUT[2];
                a[0].type = 0; a[0].mi.dx = 0; a[0].mi.dy = 0; a[0].mi.mouseData = 0; a[0].mi.dwFlags = downFlag; a[0].mi.time = 0; a[0].mi.dwExtraInfo = tag;
                a[1].type = 0; a[1].mi.dx = 0; a[1].mi.dy = 0; a[1].mi.mouseData = 0; a[1].mi.dwFlags = upFlag; a[1].mi.time = 0; a[1].mi.dwExtraInfo = tag;
                SendInput(2, a, Marshal.SizeOf(typeof(INPUT)));
            }
            catch { }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx, dy;
            public uint mouseData, dwFlags, time;
            public IntPtr dwExtraInfo;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public MOUSEINPUT mi;
        }
        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
        public const int WM_CLOSE = 0x0010;

        // 系统右键菜单的窗口类名固定是 "#32768"。手势呼出圆盘之后下层可能顺手弹一个，
        // 找到它关掉即可，比偷偷吞事件安全得多（吞事件那条路踩过，会把整台机器的鼠标搞坏）。
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindow(string cls, string name);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        public static bool RightButtonDown()
        {
            return (GetAsyncKeyState(0x02) & 0x8000) != 0;
        }

        public static bool MiddleButtonDown()
        {
            return (GetAsyncKeyState(0x04) & 0x8000) != 0;
        }

        // mode：1 = 右键，2 = 中键
        public static bool ButtonDown(int mode)
        {
            if (mode == 1) return RightButtonDown();
            if (mode == 2) return MiddleButtonDown();
            return false;
        }
        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")]
        public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")]
        public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
        [DllImport("user32.dll")]
        public static extern uint MapVirtualKey(uint uCode, uint uMapType);
        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT p);

        [DllImport("user32.dll")]
        public static extern IntPtr WindowFromPoint(POINT p);

        [DllImport("user32.dll")]
        public static extern IntPtr GetAncestor(IntPtr h, uint flags);

        [DllImport("user32.dll")]
        public static extern IntPtr GetParent(IntPtr h);

        [DllImport("user32.dll")]
        public static extern int GetClassName(IntPtr h, StringBuilder sb, int max);

        public const uint GA_ROOT = 2;

        public static string ClassOfWindow(IntPtr h)
        {
            if (h == IntPtr.Zero) return "";
            try
            {
                StringBuilder sb = new StringBuilder(260);
                GetClassName(h, sb, sb.Capacity);
                return sb.ToString();
            }
            catch { return ""; }
        }

        // 真·桌面（Progman / WorkerW）——只有这一片区域算"桌面"
        public static bool IsDesktopWindow(IntPtr h)
        {
            if (h == IntPtr.Zero) return false;
            string c = ClassOfWindow(h);
            if (c == "Progman" || c == "WorkerW") return true;
            // 注意：SHELLDLL_DefView 在桌面和每个文件夹窗口里都有同名的一份，
            // 不能凭它就算桌面，得看它能不能一路追到 Progman/WorkerW。
            IntPtr root = GetAncestor(h, GA_ROOT);
            if (root == IntPtr.Zero || root == h) return false;   // 顶级窗口（文件夹、应用）不是桌面
            IntPtr up = h;
            for (int k = 0; k < 12; k++)
            {
                up = GetParent(up);
                if (up == IntPtr.Zero) break;
                string cc = ClassOfWindow(up);
                if (cc == "Progman" || cc == "WorkerW") return true;
            }
            return false;
        }

        static bool IsDeskClass(string c)
        {
            return c == "Progman" || c == "WorkerW" || c == "SHELLDLL_DefView";
        }

        // 任务栏（含第二屏任务栏、托盘弹出窗、它们的子控件）——不属于桌面，也不该认成桌面
        public static bool IsTaskbarWindow(IntPtr h)
        {
            if (h == IntPtr.Zero) return false;
            if (IsBarClass(ClassOfWindow(h))) return true;
            IntPtr up = h;
            for (int k = 0; k < 6; k++)
            {
                up = GetParent(up);
                if (up == IntPtr.Zero) break;
                if (IsBarClass(ClassOfWindow(up))) return true;
            }
            return false;
        }

        static bool IsBarClass(string c)
        {
            return c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd" || c == "TrayNotifyWnd"
                || c == "NotifyIconOverflowWindow" || c == "TaskListThumbnailWnd";
        }

        // 兼容旧调用：桌面或任务栏都算 shell
        public static bool IsShellWindow(IntPtr h)
        {
            return IsDesktopWindow(h) || IsTaskbarWindow(h);
        }

        public static string WindowTitle(IntPtr h)
        {
            if (h == IntPtr.Zero) return "";
            int len = GetWindowTextLength(h);
            StringBuilder sb = new StringBuilder(len + 4);
            GetWindowText(h, sb, sb.Capacity);
            return sb.ToString();
        }

        public static string ProcessNameOfWindow(IntPtr h)
        {
            if (h == IntPtr.Zero) return "";
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            if (pid == 0) return "";
            try
            {
                using (Process p = Process.GetProcessById((int)pid)) return p.ProcessName;
            }
            catch { return ""; }
        }

        public static void ForceForeground(IntPtr h)
        {
            if (h == IntPtr.Zero) return;
            if (GetForegroundWindow() == h) return;
            uint pid;
            uint tidFg = GetWindowThreadProcessId(GetForegroundWindow(), out pid);
            uint tidCur = GetCurrentThreadId();
            bool attached = false;
            try
            {
                if (tidFg != 0 && tidFg != tidCur) attached = AttachThreadInput(tidCur, tidFg, true);
                SetForegroundWindow(h);
            }
            catch { }
            finally
            {
                if (attached) { try { AttachThreadInput(tidCur, tidFg, false); } catch { } }
            }
        }
    }

    // ========================= 快捷键解析 / 发送按键 =========================
    public static class Hotkey
    {
        public static bool Parse(string text, out uint mods, out uint vk, out string canonical)
        {
            mods = 0; vk = 0; canonical = text;
            if (string.IsNullOrEmpty(text)) return false;
            string[] parts = text.Split('+');
            List<string> names = new List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p.Length == 0) continue;
                string low = p.ToLowerInvariant();
                if (i < parts.Length - 1)
                {
                    if (low == "ctrl" || low == "control") { mods |= Native.MOD_CONTROL; names.Add("Ctrl"); continue; }
                    if (low == "alt") { mods |= Native.MOD_ALT; names.Add("Alt"); continue; }
                    if (low == "shift") { mods |= Native.MOD_SHIFT; names.Add("Shift"); continue; }
                    if (low == "win" || low == "windows") { mods |= Native.MOD_WIN; names.Add("Win"); continue; }
                }
                uint k = Vk(p);
                if (k == 0) return false;
                vk = k;
                names.Add(Pretty(p));
            }
            if (vk == 0) return false;
            canonical = string.Join("+", names.ToArray());
            return true;
        }

        public static uint Vk(string name)
        {
            if (string.IsNullOrEmpty(name)) return 0;
            string k = name.Trim();
            if (k.Length == 1)
            {
                char c = char.ToUpperInvariant(k[0]);
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) return (uint)c;
                switch (c)
                {
                    case ';': return 0xBA;
                    case '=': return 0xBB;
                    case ',': return 0xBC;
                    case '-': return 0xBD;
                    case '.': return 0xBE;
                    case '/': return 0xBF;
                    case '`': return 0xC0;
                    case '[': return 0xDB;
                    case '\\': return 0xDC;
                    case ']': return 0xDD;
                    case '\'': return 0xDE;
                }
                return 0;
            }
            string u = k.ToUpperInvariant();
            if (u.Length >= 2 && u[0] == 'F')
            {
                int n;
                if (int.TryParse(u.Substring(1), out n) && n >= 1 && n <= 24) return (uint)(0x70 + n - 1);
            }
            switch (u)
            {
                case "SPACE": return 0x20;
                case "ENTER":
                case "RETURN": return 0x0D;
                case "TAB": return 0x09;
                case "ESC":
                case "ESCAPE": return 0x1B;
                case "BACKSPACE": return 0x08;
                case "DELETE":
                case "DEL": return 0x2E;
                case "INSERT":
                case "INS": return 0x2D;
                case "HOME": return 0x24;
                case "END": return 0x23;
                case "PAGEUP":
                case "PGUP": return 0x21;
                case "PAGEDOWN":
                case "PGDN": return 0x22;
                case "UP": return 0x26;
                case "DOWN": return 0x28;
                case "LEFT": return 0x25;
                case "RIGHT": return 0x27;
                case "PRINTSCREEN": return 0x2C;
                case "CAPSLOCK": return 0x14;
            }
            return 0;
        }

        public static string VkName(uint vk)
        {
            if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
            if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x70 + 1);
            switch (vk)
            {
                case 0x20: return "Space";
                case 0x0D: return "Enter";
                case 0x09: return "Tab";
                case 0x1B: return "Esc";
                case 0x08: return "Backspace";
                case 0x2E: return "Delete";
                case 0x2D: return "Insert";
                case 0x24: return "Home";
                case 0x23: return "End";
                case 0x21: return "PgUp";
                case 0x22: return "PgDn";
                case 0x26: return "Up";
                case 0x28: return "Down";
                case 0x25: return "Left";
                case 0x27: return "Right";
                case 0xBA: return ";";
                case 0xBB: return "=";
                case 0xBC: return ",";
                case 0xBD: return "-";
                case 0xBE: return ".";
                case 0xBF: return "/";
                case 0xC0: return "`";
                case 0xDB: return "[";
                case 0xDC: return "\\";
                case 0xDD: return "]";
                case 0xDE: return "'";
            }
            return "";
        }

        static string Pretty(string name)
        {
            string k = name.Trim();
            if (k.Length == 1) return k.ToUpperInvariant();
            string u = k.ToUpperInvariant();
            if (u == "ESCAPE") return "Esc";
            if (u == "PAGEUP" || u == "PGUP") return "PgUp";
            if (u == "PAGEDOWN" || u == "PGDN") return "PgDn";
            if (u == "BACKSPACE") return "Backspace";
            if (u == "SPACE") return "Space";
            if (u == "DELETE" || u == "DEL") return "Delete";
            if (u == "INSERT" || u == "INS") return "Insert";
            if (u == "PRINTSCREEN") return "PrintScreen";
            if (u == "CAPSLOCK") return "CapsLock";
            if (u.Length > 1) return char.ToUpperInvariant(u[0]) + u.Substring(1).ToLowerInvariant();
            return u;
        }

        public static void Send(string seq)
        {
            if (string.IsNullOrEmpty(seq)) return;
            string[] steps = seq.Split('|');
            for (int i = 0; i < steps.Length; i++)
            {
                if (i > 0) System.Threading.Thread.Sleep(120);
                SendOne(steps[i].Trim());
            }
        }

        static bool IsExtended(uint vk)
        {
            switch (vk)
            {
                case 0x21: case 0x22: case 0x23: case 0x24: case 0x25: case 0x26: case 0x27: case 0x28:
                case 0x2D: case 0x2E: case 0x5B: case 0x5C: case 0xA3: case 0xA5:
                    return true;
            }
            return false;
        }

        static void Down(uint vk)
        {
            byte scan = (byte)Native.MapVirtualKey(vk, 0);
            Native.keybd_event((byte)vk, scan, IsExtended(vk) ? 1u : 0u, UIntPtr.Zero);
        }

        static void Up(uint vk)
        {
            byte scan = (byte)Native.MapVirtualKey(vk, 0);
            uint flag = 0x0002;
            if (IsExtended(vk)) flag |= 0x0001;
            Native.keybd_event((byte)vk, scan, flag, UIntPtr.Zero);
        }

        static void SendOne(string step)
        {
            if (step.Length == 0) return;
            List<uint> mods = new List<uint>();
            uint vk = 0;
            string[] parts = step.Split('+');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p.Length == 0) continue;
                if (i < parts.Length - 1)
                {
                    string low = p.ToLowerInvariant();
                    if (low == "ctrl" || low == "control") { mods.Add(0x11); continue; }
                    if (low == "alt") { mods.Add(0x12); continue; }
                    if (low == "shift") { mods.Add(0x10); continue; }
                    if (low == "win" || low == "windows") { mods.Add(0x5B); continue; }
                }
                uint k = Vk(p);
                if (k != 0) vk = k;
            }
            if (vk == 0) return;
            foreach (uint m in mods) Down(m);
            System.Threading.Thread.Sleep(15);
            Down(vk);
            System.Threading.Thread.Sleep(25);
            Up(vk);
            for (int i = mods.Count - 1; i >= 0; i--) Up(mods[i]);
        }
    }

    // ========================= 界面偏好（从配置里同步过来） =========================
    public static class UiPrefs
    {
        // 0 = 一直显示名称，1 = 鼠标移上去才显示，2 = 不显示
        public static int LabelMode = 1;

        public static string LabelModeName(int m)
        {
            if (m == 0) return "一直显示";
            if (m == 2) return "不显示";
            return "鼠标移上去才显示";
        }
    }

    // ========================= 赛博朋克配色 =========================
    public static class Neon
    {

        // 图标用的字体：优先能画 emoji 的，避免出现空方块
        static string iconFamily;
        public static string IconFamily
        {
            get
            {
                if (iconFamily != null) return iconFamily;
                string[] cand = new string[] { "Segoe UI Emoji", "Segoe UI Symbol", "Microsoft YaHei UI" };
                iconFamily = "Microsoft YaHei UI";
                foreach (string c in cand)
                {
                    try
                    {
                        using (Font f = new Font(c, 12f))
                        {
                            if (string.Equals(f.Name, c, StringComparison.OrdinalIgnoreCase))
                            {
                                iconFamily = c;
                                break;
                            }
                        }
                    }
                    catch { }
                }
                return iconFamily;
            }
        }

        public static readonly Color Cyan = Color.FromArgb(0, 238, 255);
        public static readonly Color Magenta = Color.FromArgb(255, 46, 151);
        public static readonly Color Violet = Color.FromArgb(150, 96, 255);
        public static readonly Color Lime = Color.FromArgb(120, 255, 190);

        public static readonly Color BgOuter = Color.FromArgb(6, 4, 12);
        public static readonly Color BgInner = Color.FromArgb(30, 12, 52);
        public static readonly Color Chip = Color.FromArgb(16, 13, 30);
        public static readonly Color Hub = Color.FromArgb(12, 9, 24);
        public static readonly Color Text = Color.FromArgb(226, 246, 255);
        public static readonly Color TextDim = Color.FromArgb(132, 150, 178);

        public static Color Accent(int i)
        {
            int k = i % 3;
            if (k == 1) return Magenta;
            if (k == 2) return Violet;
            return Cyan;
        }

        public static Color Alpha(Color c, int a)
        {
            return Color.FromArgb(a, c.R, c.G, c.B);
        }

        // 两色插值
        public static Color Mix(Color a, Color b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        // 霓虹外发光：由外到内画几层半透明粗线
        public static void Glow(Graphics g, RectangleF r, Color c, int strength)
        {
            for (int i = 3; i >= 1; i--)
            {
                float w = i * 2.2f;
                int a = (int)(strength * (0.30f / i));
                using (Pen p = new Pen(Alpha(c, a), w))
                    g.DrawEllipse(p, r.X - w / 2, r.Y - w / 2, r.Width + w, r.Height + w);
            }
        }

        // 扫描线质感：极淡的横向细线
        public static void ScanLines(Graphics g, Rectangle area, Color c)
        {
            using (Pen p = new Pen(Alpha(c, 7), 1f))
            {
                for (int y = area.Top; y < area.Bottom; y += 5)
                    g.DrawLine(p, area.Left, y, area.Right, y);
            }
        }
    }

    // ========================= 圆形图标按钮 =========================
    // 不是窗口控件了：只是个"画自己 + 报命中"的物件，全部由面板一次画完，
    // 这样圆边能用真正的抗锯齿，也不会出现子控件贴背景导致的方块。
    public class ItemButton
    {
        public Item Data;
        public int Index;
        public int Slot;         // 0~7 外圈，8~15 内圈
        public Color Accent = Neon.Cyan;
        public Image Img;        // 真图标（从 exe 里抽出来的那类），有就不画字符
        public int Pad;          // 外扩空白，用来画发光
        public float IconPt = 13f;
        public Rectangle Bounds;
        public bool Hover;
        Font iconFont, numFont, labelFont, iconBigFont;

        public ItemButton()
        {
            labelFont = new Font("Microsoft YaHei UI", 7.5f);
        }

        // 按圆圈直径（逻辑像素）决定图标和文字大小
        public void SetSizes(int diam)
        {
            IconPt = (float)Math.Round(diam * 0.19f, 1);
            Font old = labelFont;
            labelFont = new Font("Microsoft YaHei UI", (float)Math.Round(diam * 0.098f, 1));
            if (old != null) old.Dispose();
            if (iconFont != null) iconFont.Dispose();
            iconFont = new Font(Neon.IconFamily, IconPt);
            if (iconBigFont != null) iconBigFont.Dispose();
            iconBigFont = new Font(Neon.IconFamily, (float)Math.Round(diam * 0.26f, 1));
            if (numFont != null) numFont.Dispose();
            numFont = new Font("Consolas", Math.Max(6.5f, IconPt * 0.58f));
        }

        // 面板每次呼出都会新建一个，按钮的字体是 GDI 对象，必须自己收掉，否则一次呼出漏几十个
        public void Dispose()
        {
            if (iconFont != null) { iconFont.Dispose(); iconFont = null; }
            if (iconBigFont != null) { iconBigFont.Dispose(); iconBigFont = null; }
            if (numFont != null) { numFont.Dispose(); numFont = null; }
            if (labelFont != null) { labelFont.Dispose(); labelFont = null; }
        }

        // 圆心命中：对着圆边缘点也算"点到了"
        public bool HitTest(Point p)
        {
            int cx = Bounds.X + Bounds.Width / 2;
            int cy = Bounds.Y + Bounds.Height / 2;
            int r = Bounds.Width / 2 - Pad;
            int dx = p.X - cx, dy = p.Y - cy;
            return dx * dx + dy * dy <= r * r;
        }

        void DrawLabel(Graphics g, string label, Rectangle rect, Color color)
        {
            if (string.IsNullOrEmpty(label)) return;

            string l1 = label;
            string l2 = null;
            float size = FitOne(g, label, rect.Width, 5f);
            if (size < 0f)
            {
                int sp = FindSplit(label);
                string a = label.Substring(0, sp).Trim();
                string b = label.Substring(sp).Trim();
                if (b.Length == 0) { size = 6f; }
                else { l1 = a; l2 = b; size = FitSize(g, l1, l2, rect.Width); }
            }

            Font use = labelFont;
            bool own = false;
            if (Math.Abs(size - labelFont.SizeInPoints) > 0.01f) { use = new Font(labelFont.FontFamily, size); own = true; }
            int lineH = (int)Math.Ceiling(use.GetHeight(g)) + 2;
            int total = l2 == null ? lineH : lineH * 2;
            int y = rect.Y + Math.Max(0, (rect.Height - total) / 2);
            TextFormatFlags ff = TextFormatFlags.HorizontalCenter | TextFormatFlags.Top
                | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g, l1, use, new Rectangle(rect.X, y, rect.Width, lineH), color, ff);
            if (l2 != null)
                TextRenderer.DrawText(g, l2, use, new Rectangle(rect.X, y + lineH, rect.Width, lineH), color, ff);
            if (own) use.Dispose();
        }

        // 中文按字数平分，英文尽量在空格处断开
        int FindSplit(string s)
        {
            int mid = s.Length / 2;
            int best = mid;
            int sp = s.LastIndexOf(' ', Math.Min(mid + 2, s.Length - 1));
            if (sp > 0 && s.Length - sp <= 6) best = sp;
            if (best <= 0) best = 1;
            if (best >= s.Length) best = s.Length - 1;
            return best;
        }

        // 单行能放下就返回可用字号，放不下返回 -1
        float FitOne(Graphics g, string text, int maxW, float minSize)
        {
            TextFormatFlags ff = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            int budget = maxW - 6;
            if (TextRenderer.MeasureText(g, text, labelFont, new Size(int.MaxValue, int.MaxValue), ff).Width <= budget)
                return labelFont.SizeInPoints;
            float s = labelFont.SizeInPoints - 0.5f;
            while (s >= minSize)
            {
                using (Font f = new Font(labelFont.FontFamily, s))
                {
                    if (TextRenderer.MeasureText(g, text, f, new Size(int.MaxValue, int.MaxValue), ff).Width <= budget)
                        return s;
                }
                s -= 0.5f;
            }
            return -1f;
        }

        float FitSize(Graphics g, string l1, string l2, int maxW)
        {
            TextFormatFlags ff = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            int budget = maxW - 6;
            float s = labelFont.SizeInPoints;
            while (s > 6f)
            {
                using (Font f = new Font(labelFont.FontFamily, s))
                {
                    int w1 = TextRenderer.MeasureText(g, l1, f, new Size(int.MaxValue, int.MaxValue), ff).Width;
                    int w2 = l2 == null ? 0 : TextRenderer.MeasureText(g, l2, f, new Size(int.MaxValue, int.MaxValue), ff).Width;
                    if (w1 <= budget && w2 <= budget) return s;
                }
                s -= 0.5f;
            }
            return 6f;
        }

        // 由面板调用：origin 是这个按钮在面板里的左上角。
        // 注意 GDI 的文字绘制不认 GDI+ 的坐标变换，所以这里一律给坐标加偏移，不做 TranslateTransform。
        public void Draw(Graphics g, Point origin)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            int p = Pad;
            int w = Bounds.Width, h = Bounds.Height;
            int ox = origin.X, oy = origin.Y;
            Rectangle r = new Rectangle(ox + p, oy + p, w - p * 2 - 1, h - p * 2 - 1);
            RectangleF rf = new RectangleF(r.X, r.Y, r.Width, r.Height);

            // 外发光：贴着圆外侧的一圈柔光
            if (Hover)
            {
                for (int i = 3; i >= 1; i--)
                {
                    float wd = i * 2.0f + 1f;
                    using (Pen gp = new Pen(Neon.Alpha(Accent, (int)(70 * (0.4f / i))), wd))
                        g.DrawEllipse(gp, rf.X - wd / 2, rf.Y - wd / 2, rf.Width + wd, rf.Height + wd);
                }
            }

            // 底盘：纯色，外面一圈同色描边让圆边更结实
            using (SolidBrush sb = new SolidBrush(Hover ? Color.FromArgb(30, 25, 52) : Color.FromArgb(18, 15, 32)))
                g.FillEllipse(sb, rf);
            if (Hover)
            {
                using (Pen pen = new Pen(Accent, 2.2f))
                    g.DrawEllipse(pen, rf);
                using (Pen in1 = new Pen(Neon.Alpha(Color.White, 90), 1f))
                    g.DrawEllipse(in1, rf.X + 3, rf.Y + 3, rf.Width - 6, rf.Height - 6);
            }
            else
            {
                using (Pen pen = new Pen(Neon.Alpha(Accent, 170), 1.5f))
                    g.DrawEllipse(pen, rf);
            }

            string icon = Data == null ? "" : Data.Icon;
            string label = Data == null ? "" : Data.Label;
            int labelTop;

            // 名称显示方式：0 一直显示 / 1 只在"选中"时靠格子高亮（不写字）/ 2 不显示
            int lm = UiPrefs.LabelMode;
            bool showLabel = (lm == 0);

            if (Img != null)
            {
                int side = (int)(Math.Min(r.Width, r.Height) * (showLabel ? 0.52 : 0.64));
                int top = showLabel ? (int)(r.Height * 0.07) : (int)(r.Height * 0.18);
                Rectangle irect = new Rectangle(r.X + (r.Width - side) / 2, r.Y + top, side, side);
                InterpolationMode oldIm = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(Img, irect);
                g.InterpolationMode = oldIm;
                labelTop = r.Y + (int)(r.Height * 0.60);
            }
            else if (!string.IsNullOrEmpty(icon))
            {
                if (showLabel)
                {
                    Rectangle iconRect = new Rectangle(r.X, r.Y + (int)(r.Height * 0.10), r.Width, (int)(r.Height * 0.40));
                    TextRenderer.DrawText(g, icon, iconFont, iconRect, Hover ? Color.White : Neon.Text,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    labelTop = r.Y + (int)(r.Height * 0.52);
                }
                else
                {
                    Rectangle iconRect = new Rectangle(r.X, r.Y + (int)(r.Height * 0.12), r.Width, (int)(r.Height * 0.76));
                    TextRenderer.DrawText(g, icon, iconBigFont, iconRect, Hover ? Color.White : Neon.Text,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    labelTop = r.Y + (int)(r.Height * 0.40);
                }
            }
            else
            {
                labelTop = r.Y + (int)(r.Height * (showLabel ? 0.28 : 0.40));
            }

            if (showLabel)
            {
                Rectangle textRect = new Rectangle(r.X + (int)(r.Width * 0.04), labelTop,
                    (int)(r.Width * 0.92), r.Bottom - labelTop - (int)(r.Height * 0.06));
                DrawLabel(g, label, textRect, Hover ? Color.White : Neon.Text);
            }
        }
    }

    // ========================= 16 格位布局 =========================
    // 格位 0~7 = 外圈（正上方开始顺时针），8~15 = 内圈（同样从正上方开始）
    public static class SlotLayout
    {
        public const int Count = 16;
        public const int PerRing = 8;

        public static bool IsOuter(int slot) { return slot < PerRing; }

        // 把面板里的项解析成"格位 → 项"。手工指定过格位的先用，
        // 其余的自动排：8 个以内外一半内一半，超过 8 个外圈放满再进内圈。
        public static Item[] Resolve(Profile p)
        {
            Item[] map = new Item[Count];
            List<Item> rest = new List<Item>();
            if (p != null && p.Items != null)
            {
                foreach (Item it in p.Items)
                {
                    if (it.Slot >= 0 && it.Slot < Count && map[it.Slot] == null) map[it.Slot] = it;
                    else rest.Add(it);
                }
            }
            int placed = 0;
            for (int s = 0; s < Count; s++) if (map[s] != null) placed++;
            int n = placed + rest.Count;
            if (rest.Count == 0) return map;

            int eo = 0, ei = 0;
            for (int s = 0; s < PerRing; s++) if (map[s] != null) eo++;
            for (int s = PerRing; s < Count; s++) if (map[s] != null) ei++;

            int wantOuter = n <= PerRing ? (n + 1) / 2 : PerRing;
            int autoOuter = wantOuter - eo;
            if (autoOuter < 0) autoOuter = 0;
            if (autoOuter > rest.Count) autoOuter = rest.Count;
            int autoInner = rest.Count - autoOuter;
            if (ei + autoInner > PerRing) autoInner = PerRing - ei;
            if (autoInner < 0) autoInner = 0;
            autoOuter = rest.Count - autoInner;
            if (eo + autoOuter > PerRing) autoOuter = PerRing - eo;
            autoInner = rest.Count - autoOuter;

            int used = 0;
            used = PutEven(map, rest, used, 0, autoOuter);
            PutEven(map, rest, used, PerRing, autoInner);

            // 还剩的（位置不够等情况）就塞进任何空格
            foreach (Item it in rest)
            {
                if (Contains(map, it)) continue;
                for (int s = 0; s < Count; s++) if (map[s] == null) { map[s] = it; break; }
            }
            return map;
        }

        static bool Contains(Item[] map, Item it)
        {
            for (int s = 0; s < Count; s++) if (map[s] == it) return true;
            return false;
        }

        static int IndexOf(Item[] map, Item it)
        {
            for (int s = 0; s < Count; s++) if (map[s] == it) return s;
            return -1;
        }

        // 在 [start, start+8) 里等间隔挑空位放进去（不压别人）
        static int PutEven(Item[] map, List<Item> rest, int offset, int start, int count)
        {
            if (count <= 0) return offset;
            List<int> free = new List<int>();
            for (int s = start; s < start + PerRing; s++) if (map[s] == null) free.Add(s);
            if (free.Count == 0) return offset;
            int done = 0;
            for (int k = 0; k < count && offset + k < rest.Count; k++)
            {
                int idx = (int)Math.Round(k * (double)free.Count / count);
                if (idx >= free.Count) idx = free.Count - 1;
                map[free[idx]] = rest[offset + k];
                free.RemoveAt(idx);
                done++;
            }
            return offset + done;
        }
    }

    // ========================= 圆形呼出面板 =========================
    public class RadialPanel : Form
    {
        Profile profile;
        IntPtr targetWindow;
        Action<string> notify;
        List<ItemButton> buttons = new List<ItemButton>();

        int ringR, centerR, winR;
        const int Slots = 8;                  // 每圈固定 8 个格位
        int outerD, innerD, innerRingR;       // 双圈时用
        int bandOuter, bandInner;             // 两圈格子带的半宽（图标半径 + 留白）
        Item[] slotMap = new Item[SlotLayout.Count];
        bool twoRing;
        int btnPad;
        Timer focusTimer;
        int focusTries;
        DateTime shownAt;
        bool closing;
        bool everActivated;      // 面板是否真的被激活过（没激活过就不该因为"失活"而关）
        DateTime lostAt = DateTime.MinValue;   // 第一次发现"既没焦点、鼠标也不在圆盘上"的时刻

        // 鼠标呼出（按住右键/中键拖动）时用：0 = 不是鼠标呼出的；
        // 1/2 = 由哪个键呼出（这期间不按"失活"和"移出圆圈 700ms"来关，只看那个键还按不按着）
        public int GestureButton = 0;
        public bool GestureDone = false;

        // 这一次是不是"鼠标手势呼出"的。用记号：手势松手那一下会让下面的窗口弹出右键菜单，
        // 把马上要发的快捷键吃掉（浏览器里就是"没关标签，只弹了菜单"），需要特殊处理一下。
        public bool FromGesture = false;

        // 鼠标呼出时用：这种圆盘不抢焦点（不激活）。
        // 原窗口一直是前台，所以松手执行动作时不用来回切窗口，也就不会卡一下。
        bool noActivate;

        public RadialPanel(Profile p, IntPtr target, Action<string> notifyCb) : this(p, target, notifyCb, false) { }

        public RadialPanel(Profile p, IntPtr target, Action<string> notifyCb, bool quiet)
        {
            profile = p;
            targetWindow = target;
            notify = notifyCb;
            noActivate = quiet;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = Neon.BgOuter;
            Font = new Font("Microsoft YaHei UI", 8f);
            ImeMode = ImeMode.Disable;
            AutoScaleMode = AutoScaleMode.None;
            Text = "一步";
            KeyPreview = true;

            hubFont = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            escFont = new Font("Consolas", 7f);

            btnPad = Dpi.Px(7);

            {
                // 一圈 8 格，每格是"两条圆弧 + 两条半径线"框出来的格子，
                // 图标永远落在格子正中间，不会压到线上。
                double sinHalf = Math.Sin(Math.PI / Slots);   // 相邻两格中心夹角的一半 (22.5°)
                centerR = Dpi.Px(28);                          // 中心枢纽半径
                outerD = Dpi.Px(60);                           // 外圈图标直径
                innerD = Dpi.Px(48);                           // 内圈图标直径

                int hubGap = Dpi.Px(9);                        // 枢纽边缘 → 内圈格子带内边
                int pad = Dpi.Px(6);                           // 图标边缘 → 格子线
                int bandGap = Dpi.Px(13);                      // 内圈格子带外边 → 外圈格子带内边
                int rimGap = Dpi.Px(14);                       // 外圈格子带外边 → 窗口边

                bandOuter = outerD / 2 + pad;
                bandInner = innerD / 2 + pad;

                // 同一圈里相邻两个图标的弦长要放得下图标
                int chordOuter = (int)Math.Ceiling((outerD + Dpi.Px(8)) / (2 * sinHalf));
                int chordInner = (int)Math.Ceiling((innerD + Dpi.Px(8)) / (2 * sinHalf));

                // 永远是两圈（格子画满 16 个），哪个格子放什么由 slot 决定
                twoRing = true;
                innerRingR = Math.Max(chordInner, centerR + hubGap + bandInner);
                ringR = Math.Max(chordOuter, innerRingR + bandInner + bandGap + bandOuter);
                winR = ringR + bandOuter + rimGap;
            }

            slotMap = SlotLayout.Resolve(profile);
            for (int s = 0; s < SlotLayout.Count; s++)
            {
                if (slotMap[s] == null) continue;
                ItemButton b = new ItemButton();
                b.Data = slotMap[s];
                b.Slot = s;
                b.Index = s + 1;               // 数字键按格位顺序
                b.Pad = btnPad;
                b.Accent = Neon.Accent(s);
                if (!string.IsNullOrEmpty(slotMap[s].IconPng)) b.Img = IconStore.Get(slotMap[s].IconPng);
                b.SetSizes((int)Math.Round((s < 8 ? outerD : innerD) / Dpi.S));
                buttons.Add(b);
            }
        }

        void ItemClicked(ItemButton b)
        {
            if (b == null) return;
            RunItem(b.Data);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            LayoutCircle();
        }

        protected override bool ShowWithoutActivation { get { return noActivate; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                if (noActivate) cp.ExStyle |= 0x08000000;   // WS_EX_NOACTIVATE：点了也不抢焦点
                return cp;
            }
        }

        void LayoutCircle()
        {
            int d = winR * 2;
            if (ClientSize.Width != d) ClientSize = new Size(d, d);

            for (int i = 0; i < buttons.Count; i++)
            {
                ItemButton b = buttons[i];
                bool isOuter = b.Slot < Slots;
                int k = b.Slot % Slots;
                double ang = AngleOf(k) * Math.PI / 180.0;
                Place(b, isOuter ? ringR : innerRingR, ang, isOuter ? outerD : innerD);
            }

            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddEllipse(0, 0, d, d);
                Region old = Region;
                Region = new Region(gp);
                if (old != null) old.Dispose();
            }
        }

        // 格位中心角度：内外两圈共用同一套角度（径向对齐），格子边界才能连成一条直线
        double AngleOf(int slot)
        {
            return -90.0 + slot * 360.0 / Slots;
        }

        // 格子边界角度：正好落在相邻两个格位的正中间，不会穿过图标
        double BorderOf(int slot)
        {
            return -90.0 + (slot + 0.5) * 360.0 / Slots;
        }

        void Place(ItemButton b, int radius, double angRad, int diam)
        {
            int cx = winR + (int)Math.Round(radius * Math.Cos(angRad));
            int cy = winR + (int)Math.Round(radius * Math.Sin(angRad));
            int box = diam + btnPad * 2;
            b.Bounds = new Rectangle(cx - box / 2, cy - box / 2, box, box);
        }

        // 鼠标落在哪个格子上（-1 = 不在任何格子上）：
        // 先按图标本身那个圆算；没压中圆，就按"离哪个格子的中心最近"来算。
        // 这样整个格子里都有反应，不用非要压在图标正中间（鼠标呼出的手感全靠这个）。
        int SlotAtPoint(Point p)
        {
            foreach (ItemButton b in buttons)
                if (b.HitTest(p)) return b.Slot;

            double dx = p.X - winR;
            double dy = p.Y - winR;
            double r = Math.Sqrt(dx * dx + dy * dy);
            bool outer;
            if (r >= innerRingR - bandInner && r <= innerRingR + bandInner) outer = false;
            else if (r > innerRingR + bandInner && r <= ringR + bandOuter) outer = true;
            else return -1;

            double ang = Math.Atan2(dy, dx) * 180.0 / Math.PI;
            int best = -1;
            double bestDiff = 999;
            for (int k = 0; k < Slots; k++)
            {
                double diff = Math.Abs(Norm180(ang - AngleOf(k)));
                if (diff < bestDiff) { bestDiff = diff; best = k; }
            }
            if (best < 0 || bestDiff > 180.0 / Slots) return -1;
            return outer ? best : best + Slots;
        }

        ItemButton HitTest(Point p)
        {
            int s = SlotAtPoint(p);
            if (s < 0) return null;
            foreach (ItemButton b in buttons)
                if (b.Slot == s) return b;
            return null;
        }

        // 鼠标（屏幕坐标）落在哪个格子，鼠标呼出时由钩子来问
        public int SlotAtScreen(Point screenPt)
        {
            if (!Visible) return -1;
            Point c = PointToClient(screenPt);
            if (c.X < 0 || c.Y < 0 || c.X >= ClientSize.Width || c.Y >= ClientSize.Height) return -1;
            return SlotAtPoint(c);
        }

        // 鼠标呼出时高亮由钩子驱动（不依赖窗口能不能收到鼠标移动消息）
        public void SetHoverSlot(int slot)
        {
            bool changed = false;
            foreach (ItemButton b in buttons)
            {
                bool on = (slot >= 0 && b.Slot == slot);
                if (b.Hover != on) { b.Hover = on; changed = true; }
            }
            if (changed) Invalidate();
        }

        static double Norm180(double a)
        {
            while (a > 180) a -= 360;
            while (a < -180) a += 360;
            return a;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            ItemButton hit = HitTest(e.Location);
            bool changed = false;
            foreach (ItemButton b in buttons)
            {
                bool on = b == hit;
                if (b.Hover != on) { b.Hover = on; changed = true; }
            }
            Cursor = hit != null ? Cursors.Hand : Cursors.Default;
            if (changed) Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            bool changed = false;
            foreach (ItemButton b in buttons)
                if (b.Hover) { b.Hover = false; changed = true; }
            Cursor = Cursors.Default;
            if (changed) Invalidate();
        }

        void DrawSlot(Graphics g, Pen p, int radius, int slot, int diam)
        {
            double a = AngleOf(slot) * Math.PI / 180.0;
            int x = winR + (int)Math.Round(radius * Math.Cos(a));
            int y = winR + (int)Math.Round(radius * Math.Sin(a));
            int r = diam / 2 - Dpi.Px(1);
            g.DrawEllipse(p, x - r, y - r, r * 2, r * 2);
        }

        // 空着的格位只在格子中心点一个小点就够了：格子本身已经被圆弧和半径线框出来了，
        // 再画整圈就变成一层多余的线圈，看着乱
        void DrawEmptySlots(Graphics g)
        {
            using (SolidBrush dot = new SolidBrush(Neon.Alpha(Neon.Cyan, 60)))
            {
                for (int s = 0; s < SlotLayout.Count; s++)
                {
                    if (slotMap[s] != null) continue;
                    bool outer = s < Slots;
                    DrawDot(g, dot, outer ? ringR : innerRingR, s % Slots);
                }
            }
        }

        void DrawDot(Graphics g, Brush b, int radius, int slot)
        {
            double a = AngleOf(slot) * Math.PI / 180.0;
            int x = winR + (int)Math.Round(radius * Math.Cos(a));
            int y = winR + (int)Math.Round(radius * Math.Sin(a));
            int r = Dpi.Px(2);
            g.FillEllipse(b, x - r, y - r, r * 2, r * 2);
        }

        void DrawRing(Graphics g, int radius, Color c, float w)
        {
            using (Pen pen = new Pen(c, w))
                g.DrawEllipse(pen, winR - radius, winR - radius, radius * 2, radius * 2);
        }

        Bitmap bgCache;

        // 圆盘底图在所有面板之间是同一张（尺寸、配色都一样，里面也不再画面板名），
        // 所以缓存成静态的：第一次呼出画一次，以后每次呼出直接贴这张图，
        // 省掉"每呼出一次就把渐变/刻度/弧线全套重画一遍"的开销。
        static Bitmap bgShared;
        Font hubFont;
        Font escFont;

        protected override void OnPaintBackground(PaintEventArgs e) { }

        // 鼠标呼出时：从圆盘中心朝鼠标拉一条引导线（跟手走），让人一眼看出"现在指着哪个方向"
        bool showGuide;
        Point guidePoint;
        Timer fade;

        protected override void OnPaint(PaintEventArgs e)
        {
            if (bgCache == null || bgCache.Width != ClientSize.Width || bgCache.Height != ClientSize.Height)
                BuildBack();
            Graphics g = e.Graphics;
            if (bgCache != null) g.DrawImageUnscaled(bgCache, 0, 0);

            if (showGuide) DrawGuide(g);

            // 选中的那一格：整块扇形窗格亮起来（这才是"选中"的反馈）
            DrawHotSector(g);

            // 按钮跟底图一起画在同一个表面上：圆边才是真正抗锯齿的，也不会出现方块
            foreach (ItemButton b in buttons)
                b.Draw(g, new Point(b.Bounds.X, b.Bounds.Y));

            DrawHubText(g);
        }

        // 鼠标压在哪一格，就把那一格所在的扇形窗格点亮一层
        void DrawHotSector(Graphics g)
        {
            ItemButton hot = null;
            foreach (ItemButton b in buttons)
                if (b.Hover) { hot = b; break; }
            if (hot == null) return;

            int k = hot.Slot % Slots;
            bool outer = hot.Slot < Slots;
            Color accent = hot.Accent;

            int rin = outer ? ringR - bandOuter : innerRingR - bandInner;
            int rout = outer ? ringR + bandOuter : innerRingR + bandInner;
            float a0 = (float)BorderOf(k - 1);
            float sweep = (float)(360.0 / Slots);

            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddArc(winR - rout, winR - rout, rout * 2, rout * 2, a0, sweep);
                path.AddArc(winR - rin, winR - rin, rin * 2, rin * 2, a0 + sweep, -sweep);
                path.CloseFigure();

                using (SolidBrush fill = new SolidBrush(Neon.Alpha(accent, 40)))
                    g.FillPath(fill, path);
                using (Pen edge = new Pen(Neon.Alpha(accent, 130), 1.3f))
                    g.DrawPath(edge, path);
            }

            // 外沿那条弧：先铺一道柔光，再压一道亮线，亮起来的感觉更明确
            using (Pen soft = new Pen(Neon.Alpha(accent, 55), 9f))
                g.DrawArc(soft, winR - rout + 4, winR - rout + 4, (rout - 4) * 2, (rout - 4) * 2, a0, sweep);
            using (Pen arc = new Pen(Neon.Alpha(accent, 200), 2.4f))
                g.DrawArc(arc, winR - rout, winR - rout, rout * 2, rout * 2, a0, sweep);

            g.SmoothingMode = old;
        }

        // 引导线：从枢纽边缘往鼠标方向拉一条由暗到亮的线，末端一个小光标环。
        // 局部重绘（只刷线的包围盒），所以跟着鼠标动也不会把整块圆盘反复重画。
        void DrawGuide(Graphics g)
        {
            double dx = guidePoint.X - winR;
            double dy = guidePoint.Y - winR;
            double len = Math.Sqrt(dx * dx + dy * dy);
            int r0 = centerR + Dpi.Px(3);
            if (len < r0 + Dpi.Px(2)) return;

            double maxL = winR - Dpi.Px(9);
            if (len > maxL) { double k = maxL / len; dx *= k; dy *= k; len = maxL; }

            float x0 = winR + (float)(dx / len * r0);
            float y0 = winR + (float)(dy / len * r0);
            float x1 = winR + (float)dx;
            float y1 = winR + (float)dy;

            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using (LinearGradientBrush glowBr = new LinearGradientBrush(
                new PointF(x0, y0), new PointF(x1, y1),
                Neon.Alpha(Neon.Cyan, 0), Neon.Alpha(Neon.Cyan, 60)))
            using (Pen glowPen = new Pen(glowBr, Dpi.Px(7f)))
            {
                glowPen.StartCap = LineCap.Round;
                glowPen.EndCap = LineCap.Round;
                g.DrawLine(glowPen, x0, y0, x1, y1);
            }

            using (LinearGradientBrush lineBr = new LinearGradientBrush(
                new PointF(x0, y0), new PointF(x1, y1),
                Neon.Alpha(Neon.Cyan, 30), Neon.Alpha(Neon.Cyan, 215)))
            using (Pen linePen = new Pen(lineBr, Dpi.Px(1.8f)))
            {
                linePen.StartCap = LineCap.Round;
                linePen.EndCap = LineCap.Round;
                g.DrawLine(linePen, x0, y0, x1, y1);
            }

            // 末端：一个小环 + 亮点
            float rr = Dpi.Px(6f);
            using (Pen ring = new Pen(Neon.Alpha(Neon.Cyan, 200), Dpi.Px(1.4f)))
                g.DrawEllipse(ring, x1 - rr, y1 - rr, rr * 2, rr * 2);
            using (SolidBrush dot = new SolidBrush(Neon.Alpha(Neon.Cyan, 235)))
                g.FillEllipse(dot, x1 - Dpi.Px(1.8f), y1 - Dpi.Px(1.8f), Dpi.Px(3.6f), Dpi.Px(3.6f));

            g.SmoothingMode = old;
        }

        Rectangle GuideBounds()
        {
            Rectangle r = new Rectangle(
                Math.Min(winR, guidePoint.X), Math.Min(winR, guidePoint.Y),
                Math.Abs(guidePoint.X - winR), Math.Abs(guidePoint.Y - winR));
            r.Inflate(Dpi.Px(14), Dpi.Px(14));
            return r;
        }

        // 传入屏幕坐标，内部换算成客户区；只刷线和上一次线的包围盒
        public void SetGuide(Point screenPt)
        {
            Rectangle old = showGuide ? GuideBounds() : Rectangle.Empty;
            guidePoint = PointToClient(screenPt);
            showGuide = true;
            Rectangle neu = GuideBounds();
            if (old.IsEmpty) Invalidate(neu);
            else Invalidate(Rectangle.Union(old, neu));
        }

        public void ClearGuide()
        {
            if (!showGuide) return;
            Rectangle old = GuideBounds();
            showGuide = false;
            Invalidate(old);
        }

        // 缓慢显现：从半透明淡到不透明，六帧、约一百三十毫秒。
        // 只改窗口的整体透明度（交给系统合成），不重画内容，所以不会拖慢。
        void StartFadeIn()
        {
            if (fade == null)
            {
                fade = new Timer();
                fade.Interval = 22;
                fade.Tick += delegate
                {
                    double o = Opacity + 0.11;
                    if (o >= 1.0) { Opacity = 1.0; fade.Stop(); }
                    else Opacity = o;
                };
            }
            Opacity = 0.45;
            fade.Start();
        }

        // 底图只画一次，缓存在静态字段里给所有面板共用
        void BuildBack()
        {
            if (bgCache != null) { bgCache = null; }
            if (ClientSize.Width < 8 || ClientSize.Height < 8) return;

            if (bgShared != null && (bgShared.Width != ClientSize.Width || bgShared.Height != ClientSize.Height))
            {
                bgShared.Dispose();
                bgShared = null;
            }
            if (bgShared == null)
            {
                Bitmap bmp = new Bitmap(ClientSize.Width, ClientSize.Height);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    // HighQuality 采样：不加这两行，1px 细圆环会画成一段段的台阶（锯齿）
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    PaintBack(g);
                }
                bgShared = bmp;
            }
            bgCache = bgShared;
        }

        void PaintBack(Graphics g)
        {
            Rectangle full = new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1);

            // 底：紫→黑的纵向渐变 + 极淡扫描线
            {
                // 渐变先画进一张 2×256 的小图，再拉伸铺满（大面积渐变刷会吃掉几十 MB）
                using (Bitmap grad = new Bitmap(2, 256))
                {
                    for (int y = 0; y < 256; y++)
                    {
                        float t = y / 255f;
                        t = t * t;
                        Color c = Color.FromArgb(
                            (int)(Neon.BgInner.R + (Neon.BgOuter.R - Neon.BgInner.R) * t),
                            (int)(Neon.BgInner.G + (Neon.BgOuter.G - Neon.BgInner.G) * t),
                            (int)(Neon.BgInner.B + (Neon.BgOuter.B - Neon.BgInner.B) * t));
                        grad.SetPixel(0, y, c);
                        grad.SetPixel(1, y, c);
                    }
                    InterpolationMode old = g.InterpolationMode;
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.DrawImage(grad, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height),
                        0, 0, 2, 256, GraphicsUnit.Pixel);
                    g.InterpolationMode = old;
                }

                // 极淡扫描线（只在圆内）
                using (GraphicsPath clip = new GraphicsPath())
                {
                    clip.AddEllipse(2, 2, ClientSize.Width - 5, ClientSize.Height - 5);
                    g.SetClip(clip, CombineMode.Intersect);
                    Neon.ScanLines(g, ClientRectangle, Neon.Cyan);
                    g.ResetClip();
                }
            }

            // 外圈刻度：只占最外那一圈空隙，不压到格子带
            using (Pen tick = new Pen(Neon.Alpha(Neon.Cyan, 40), 1f))
            {
                for (int i = 0; i < 72; i++)
                {
                    double a = i * 5.0 * Math.PI / 180.0;
                    double r1 = winR - Dpi.Px(2.5f), r2 = winR - Dpi.Px(i % 6 == 0 ? 6.5f : 5f);
                    g.DrawLine(tick,
                        (float)(winR + r1 * Math.Cos(a)), (float)(winR + r1 * Math.Sin(a)),
                        (float)(winR + r2 * Math.Cos(a)), (float)(winR + r2 * Math.Sin(a)));
                }
            }

            // 外发光 + 霓虹描边：整体往里缩 5px，别贴着窗口裁剪边，否则会被硬切出锯齿
            int inset = Dpi.Px(5);
            RectangleF edge = new RectangleF(inset, inset, ClientSize.Width - inset * 2 - 1, ClientSize.Height - inset * 2 - 1);
            using (Pen glow = new Pen(Neon.Alpha(Neon.Cyan, 34), 8f))
                g.DrawEllipse(glow, edge.X - 2, edge.Y - 2, edge.Width + 4, edge.Height + 4);
            using (Pen pen = new Pen(Neon.Alpha(Neon.Cyan, 235), 2.2f))
                g.DrawEllipse(pen, edge);
            using (Pen accent = new Pen(Neon.Alpha(Neon.Magenta, 200), 2.2f))
                g.DrawArc(accent, edge, 25f, 115f);
            using (Pen accent2 = new Pen(Neon.Alpha(Neon.Violet, 150), 2.2f))
                g.DrawArc(accent2, edge, 145f, 55f);
            // 格子线：8 条半径线，落在相邻两个图标的正中间（不会穿过图标），
            // 从枢纽边缘一直拉到外圈格子带的外沿
            {
                int startR = centerR + Dpi.Px(4);
                int endR = ringR + bandOuter - Dpi.Px(1);
                using (Pen div = new Pen(Neon.Alpha(Neon.Cyan, 46), 1.2f))
                {
                    for (int i = 0; i < Slots; i++)
                    {
                        double a = BorderOf(i) * Math.PI / 180.0;
                        g.DrawLine(div,
                            (float)(winR + startR * Math.Cos(a)), (float)(winR + startR * Math.Sin(a)),
                            (float)(winR + endR * Math.Cos(a)), (float)(winR + endR * Math.Sin(a)));
                    }
                }
            }

            // 同心圆只画三条分隔线：外圈外沿 / 两圈之间共用一条 / 内圈内沿。
            // 之前每条格子带都画上下两条弧，两圈之间就出现两条并排的线，看着臃肿。
            {
                Color cOut = Neon.Alpha(Neon.Cyan, 52);
                Color cMid = Neon.Alpha(Neon.Cyan, 66);
                DrawRing(g, ringR + bandOuter, cOut, 1.7f);
                int midR = (ringR - bandOuter + innerRingR + bandInner) / 2;
                DrawRing(g, midR, cMid, 1.6f);
                if (twoRing) DrawRing(g, innerRingR - bandInner, cMid, 1.5f);
            }

            // 空着的格位画个极淡的圈，让人一眼看出还有位置
            DrawEmptySlots(g);

            // 中心枢纽
            Rectangle hub = new Rectangle(winR - centerR, winR - centerR, centerR * 2, centerR * 2);
            using (SolidBrush hb = new SolidBrush(Neon.Hub))
                g.FillEllipse(hb, hub);
            using (Pen hp1 = new Pen(Neon.Alpha(Neon.Cyan, 30), 16f))
                g.DrawEllipse(hp1, hub.X - 8, hub.Y - 8, hub.Width + 16, hub.Height + 16);
            using (Pen hp = new Pen(Neon.Alpha(Neon.Cyan, 150), 1.5f))
                g.DrawEllipse(hp, hub);
            // 面板名和 ESC 提示不画在底图里：底图是所有面板共用的静态图（见 BuildBack），
            // 一画上面板名就没法共用了；这两行文字每帧现画，成本可以忽略。
        }

        // 中心枢纽里的面板名 + ESC 提示（每帧现画）
        void DrawHubText(Graphics g)
        {
            Rectangle hub = new Rectangle(winR - centerR, winR - centerR, centerR * 2, centerR * 2);
            Rectangle nameRect = new Rectangle(hub.X + 4, hub.Y + centerR / 2 - Dpi.Px(4), hub.Width - 8, Dpi.Px(24));
            TextRenderer.DrawText(g, profile.Name, hubFont, nameRect, Neon.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            Rectangle hintRect = new Rectangle(hub.X + 4, hub.Y + centerR + Dpi.Px(1), hub.Width - 8, Dpi.Px(15));
            TextRenderer.DrawText(g, "ESC", escFont, hintRect, Neon.Alpha(Neon.Cyan, 170),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;

            ItemButton hit = HitTest(e.Location);
            if (hit != null) { ItemClicked(hit); return; }

            int dx = e.X - winR;
            int dy = e.Y - winR;
            int r = centerR + Dpi.Px(4);
            if (dx * dx + dy * dy <= r * r) HidePanel();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { HidePanel(); return true; }
            if (keyData >= Keys.D1 && keyData <= Keys.D9)
            {
                int idx = (int)(keyData - Keys.D1);
                if (idx < buttons.Count) { RunItem(buttons[idx].Data); return true; }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        public void ShowAtCursor()
        {
            Native.POINT mp;
            Native.GetCursorPos(out mp);
            ShowAt(new Point(mp.X, mp.Y));
        }

        // 圆盘以 screenPt 为圆心弹出来（鼠标呼出时用"按下的那一点"，手感更稳）
        public void ShowAt(Point screenPt)
        {
            LayoutCircle();

            Screen sc = Screen.FromPoint(screenPt);
            Rectangle wa = sc.WorkingArea;
            int x = screenPt.X - winR;
            int y = screenPt.Y - winR;
            if (x < wa.Left) x = wa.Left;
            if (y < wa.Top) y = wa.Top;
            if (x + Width > wa.Right) x = wa.Right - Width;
            if (y + Height > wa.Bottom) y = wa.Bottom - Height;
            Location = new Point(x, y);

            Show();
            Native.ShowWindow(Handle, noActivate ? 4 : 5);   // 4 = SW_SHOWNOACTIVATE，不抢前台
            StartFadeIn();
            if (!noActivate)
            {
                Native.ForceForeground(Handle);
                Activate();
                BringToFront();
                Focus();
            }
            StartFocusGuard();
        }

        // 鼠标（屏幕坐标）落在哪个图标上
        public ItemButton HitAtScreen(Point screenPt)
        {
            if (!Visible) return null;
            Point c = PointToClient(screenPt);
            if (c.X < 0 || c.Y < 0 || c.X >= ClientSize.Width || c.Y >= ClientSize.Height) return null;
            return HitTest(c);
        }

        // 鼠标呼出松手时调用：落在图标上就执行它，落在空白就收起来、把焦点还给原来的窗口
        public void RunAtScreen(Point screenPt)
        {
            ItemButton b = HitAtScreen(screenPt);
            if (b != null) { RunItem(b.Data); return; }
            IntPtr back = targetWindow;
            HidePanel();
            if (back != IntPtr.Zero)
            {
                Delay(40, delegate { Native.ForceForeground(back); });
            }
        }

        public void HidePanel()
        {
            if (closing) return;
            closing = true;
            if (focusTimer != null) focusTimer.Stop();
            if (fade != null) fade.Stop();
            try { Hide(); } catch { }
            bgCache = null;   // 底图是静态共享的，这里只丢掉引用，不能 Dispose
            TrimLater();
        }

        // ===================== 空闲回收 =====================
        // 每呼出一次，圆盘都要重新画一遍底图、图标、渐变，这些大位图都会落在 LOH（大对象堆）上。
        // .NET 的 GC 会回收它们，但从来不主动把已经空出来的内存还给系统，
        // 于是私有提交会一直挂在几十 MB —— 任务管理器里看着就像个吃内存的大户。
        // 这里在面板收起 4 秒后（确认用户不是在连续呼出）做一次压缩 + 归还：
        // 大对象堆压缩一次、托管堆收两遍、再把工作集还给系统。
        // 放在收起之后做，用户看不到，也不会影响下一帧的速度（底图是静态缓存的）。
        static Timer trimTimer;

        // 给设置窗那边用的：它关掉之后也要收一次
        public static void TrimIdle() { TrimLater(); }


        static void TrimLater()
        {
            if (trimTimer == null)
            {
                trimTimer = new Timer();
                trimTimer.Interval = 4000;
                trimTimer.Tick += delegate
                {
                    trimTimer.Stop();
                    long before = 0;
                    try { before = System.Diagnostics.Process.GetCurrentProcess().PrivateMemorySize64; } catch { }
                    try
                    {
                        try { System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce; } catch { }
                        GC.Collect(2, GCCollectionMode.Forced, true);
                        GC.WaitForPendingFinalizers();
                        GC.Collect(2, GCCollectionMode.Forced, true);
                    }
                    catch { }
                    Native.TrimMemory();
                    try
                    {
                        long after = System.Diagnostics.Process.GetCurrentProcess().PrivateMemorySize64;
                        if (LauncherApp.Current != null)
                            LauncherApp.Current.Log("空闲回收：私有提交 " + (before / 1048576) + "MB → " + (after / 1048576) + "MB");
                    }
                    catch { }
                    // 内存刚全部还给系统，接下来几百毫秒代码页面要从磁盘换回来，
                    // 这正是钩子回调容易超时、被系统悄悄移除的时刻——稍等一下立刻补装一次
                    Timer rk = new Timer();
                    rk.Interval = 800;
                    rk.Tick += delegate { rk.Stop(); rk.Dispose(); try { MouseGesture.Reinstall(); } catch { } };
                    rk.Start();
                };
            }
            trimTimer.Stop();
            trimTimer.Start();
        }

        // 面板是每次呼出新建、收起后 Dispose 的：这里把按钮字体、底图缓存、焦点计时器一起收掉
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (focusTimer != null) { try { focusTimer.Stop(); focusTimer.Dispose(); } catch { } focusTimer = null; }
                if (fade != null) { try { fade.Stop(); fade.Dispose(); } catch { } fade = null; }
                bgCache = null;   // 同上：静态共享图不在这里释放
                if (hubFont != null) { try { hubFont.Dispose(); } catch { } hubFont = null; }
                if (escFont != null) { try { escFont.Dispose(); } catch { } escFont = null; }
                foreach (ItemButton b in buttons) { try { b.Dispose(); } catch { } }
                buttons.Clear();
            }
            base.Dispose(disposing);
        }

        // 点屏幕任何别的地方（别的窗口、桌面、任务栏）→ 面板失去激活。
        // 但注意：Chrome、部分游戏/全屏程序会主动把前台抢回去，那种情况下不能一失活就收，
        // 否则用户会看到"按了热键什么都没出来"。所以这里只记个时间，收不收交给 FocusTick 看鼠标在哪。
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (!everActivated) return;
            if ((DateTime.Now - shownAt).TotalMilliseconds < 220) return;   // 刚弹出时的抖动不要误关
            if (lostAt == DateTime.MinValue) lostAt = DateTime.Now;
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            everActivated = true;
            lostAt = DateTime.MinValue;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (ContainsFocus) everActivated = true;
        }

        void StartFocusGuard()
        {
            focusTries = 0;
            shownAt = DateTime.Now;
            lostAt = DateTime.MinValue;
            if (focusTimer == null)
            {
                focusTimer = new Timer();
                focusTimer.Interval = 60;
                focusTimer.Tick += FocusTick;
            }
            focusTimer.Start();
        }

        // 关闭规则（按重要性）：
        // 1) 鼠标左键按在圆盘外面 → 立刻收（这是用户要的"点哪都关"）；
        // 2) 鼠标一直在圆盘里 → 绝不收，哪怕焦点被别的程序抢走了（否则会被 Chrome 这类程序吃掉）；
        // 3) 没焦点 + 鼠标也不在圆盘上 → 连续 700 毫秒才收。
        void FocusTick(object sender, EventArgs e)
        {
            if (!Visible) { focusTimer.Stop(); return; }

            // 鼠标呼出模式：整个圆盘的生命周期就是"那个键按着的那段时间"。
            // 松手之后的动作由 MouseGesture 的消息去做，这里只兜底（防止消息丢了圆盘挂在屏幕上）。
            // 【注意】这里不能问系统"右键是否还按着"（GetAsyncKeyState）—— 右键按下事件已经被钩子
            // 吞掉了，系统的按键状态不会更新，问出来的永远是"松开"，圆盘就会在 1 秒后自己消失。
            // 正确的做法是看 MouseGesture.Armed：它由钩子维护，松开事件一到就变 false。
            if (GestureButton != 0)
            {
                if (GestureDone) return;
                // 【保险丝】正常情况下松手消息（WM_GEST_UP）会把圆盘收起，这里只兜底：
                // 如果钩子已经不在拦截状态（Armed=false）超过 1 秒、圆盘却还挂着，就把它收掉。
                // 不碰任何鼠标状态，只收圆盘，所以不会影响鼠标。
                if (!MouseGesture.Armed)
                {
                    if (lostAt == DateTime.MinValue) lostAt = DateTime.Now;
                    if ((DateTime.Now - lostAt).TotalMilliseconds > 1000)
                    {
                        GestureDone = true;
                        HidePanel();
                    }
                }
                else
                {
                    lostAt = DateTime.MinValue;
                }
                return;
            }

            Native.POINT pt;
            Native.GetCursorPos(out pt);
            double dx = pt.X - (Left + winR);
            double dy = pt.Y - (Top + winR);
            bool inside = dx * dx + dy * dy <= (double)winR * winR;

            if (Native.LeftButtonDown() && !inside) { HidePanel(); return; }

            if (ContainsFocus) { everActivated = true; lostAt = DateTime.MinValue; return; }

            if (inside) { lostAt = DateTime.MinValue; return; }   // 鼠标还在圆盘上，焦点没了也留着

            if (lostAt == DateTime.MinValue) lostAt = DateTime.Now;
            if ((DateTime.Now - lostAt).TotalMilliseconds > 700) { HidePanel(); return; }
        }

        static void Delay(int ms, Action a)
        {
            Timer t = new Timer();
            t.Interval = ms;
            t.Tick += delegate { t.Stop(); t.Dispose(); a(); };
            t.Start();
        }

        // 打开「常用话术」弹窗：从磁盘读话术（用到才读），弹出后选一条直接粘回原窗口。
        void OpenSnippetPanel(IntPtr win)
        {
            SnippetBook book;
            try { book = SnippetStore.Load(SnippetStore.FilePath()); }
            catch { book = new SnippetBook(); }

            // 圆盘已经 HidePanel，稍等一拍让窗口收干净再弹窗
            Delay(90, delegate
            {
                LauncherApp.ModalOpen = true;
                SnippetForm f = null;
                try
                {
                    f = new SnippetForm(book, win);
                    LauncherApp.ActiveSnippet = f;
                    f.ShowDialog();
                }
                catch { }
                finally
                {
                    LauncherApp.ActiveSnippet = null;
                    LauncherApp.ModalOpen = false;
                }
            });
        }

        // 提示条尽量短一点：像哈希那种长内容只露个头，反正完整内容已经在剪贴板里了
        static string Shorten(string s)
        {
            if (s == null) return "";
            s = s.Replace("\r\n", " ").Replace("\n", " ").Trim();
            if (s.Length <= 24) return s + " · 已复制";
            return s.Substring(0, 22) + "… · 已复制";
        }

        // 快捷键呼出的圆盘会抢焦点，执行动作前得先把焦点还给原窗口，所以要等一下；
        // 鼠标呼出的圆盘本来就没抢焦点，直接执行，省掉这 120~160 毫秒的迟滞。
        void AfterFocus(IntPtr win, Action a)
        {
            if (noActivate) { a(); return; }
            Delay(90, delegate
            {
                Native.ForceForeground(win);
                Delay(70, a);
            });
        }

        // 发一组快捷键。
        // 以前这里要绕一个弯：手势松手会让下层窗口弹出右键菜单，得先补一个 Esc 把菜单关掉，
        // 再发键（还会让菜单闪一下）。v1.2.4 改成从"按下"就接管右键之后，下层窗口全程不知道
        // 右键被动过，菜单根本不会出现，也就不需要 Esc 了——那一步反而会误伤：
        // 在浏览器里会停止页面加载，在 Excel 里会取消正在编辑的单元格。
        void SendKeysSmart(string seq)
        {
            try { Hotkey.Send(seq); } catch { }
        }

        // 启动外部程序时，把"工作目录"设成程序自己所在的文件夹。
        // 有些程序（OBS 就是典型）会去自己的工作目录下面找 locale、data 之类的东西，
        // 工作目录如果继承成「一步」的目录，就会弹 Failed to find locale/en-US.ini 然后起不来。
        // 用资源管理器双击时，系统给的工作目录正好是程序所在目录，所以那里一切正常。
        static void SetWorkDir(ProcessStartInfo psi, string path)
        {
            try
            {
                if (psi == null || string.IsNullOrEmpty(path)) return;
                string p = path.Trim().Trim('"');
                // 只有名字（notepad.exe、calc.exe）就交给系统处理，别乱改
                if (p.IndexOf('\\') < 0 && p.IndexOf('/') < 0) return;
                if (!File.Exists(p)) return;
                psi.WorkingDirectory = Path.GetDirectoryName(p);
            }
            catch { }
        }

        // 从一条命令行里取出要执行的那个程序（支持带引号的路径）
        static string FirstToken(string cmd)
        {
            if (cmd == null) return "";
            string s = cmd.Trim();
            if (s.StartsWith("\""))
            {
                int q = s.IndexOf('"', 1);
                return q > 1 ? s.Substring(1, q - 1) : "";
            }
            int sp = s.IndexOf(' ');
            return sp > 0 ? s.Substring(0, sp) : s;
        }

        void RunItem(Item it)
        {
            HidePanel();
            IntPtr win = targetWindow;

            try
            {
                if (it.Type == "quicker")
                {
                    AfterFocus(win, delegate
                    {
                        // 放进后台线程：Quicker 没在跑时要等它启动，别把界面卡住
                        System.Threading.ThreadPool.QueueUserWorkItem(delegate(object st)
                        {
                            try { QuickerBridge.Run(it.Target, it.Args); }
                            catch (Exception ex) { if (notify != null) notify("Quicker 失败：" + ex.Message); }
                        });
                    });
                    return;
                }

                if (it.Type == "keys")
                {
                    AfterFocus(win, delegate { SendKeysSmart(it.Target); });
                    return;
                }

                if (it.Type == "text")
                {
                    AfterFocus(win, delegate
                    {
                        try
                        {
                            if (it.Target.Length > 0) Clipboard.SetText(it.Target);
                        }
                        catch { }
                        SendKeysSmart("Ctrl+V");
                    });
                    return;
                }

                if (it.Type == "snippets")
                {
                    OpenSnippetPanel(win);
                    return;
                }

                // ---------- 办公小工具（都是纯本机操作，不依赖任何第三方软件） ----------
                if (it.Type == "ocr" || it.Type == "ocrt")
                {
                    // 截图取字 / 截图转表格：识别在独立小程序里做，做完就退，主程序内存不受影响
                    bool asTable = (it.Type == "ocrt");
                    string msg;
                    string got = SmallTools.CaptureAndOcr(asTable ? "table" : "text", out msg);
                    if (got == null)
                    {
                        if (msg != null && msg.Length > 0 && notify != null) notify(msg);
                        return;
                    }
                    try { Clipboard.SetText(got); } catch { }
                    if (notify != null)
                    {
                        if (asTable)
                        {
                            int rows = 1;
                            for (int i = 0; i < got.Length; i++) if (got[i] == '\n') rows++;
                            notify("已转成 " + rows + " 行表格 · Ctrl+V");
                        }
                        else
                            notify("已识别 " + got.Length + " 字 · Ctrl+V");
                    }
                    return;
                }

                if (it.Type == "stamp")
                {
                    string st = SmallTools.Stamp(it.Target);
                    AfterFocus(win, delegate
                    {
                        try { Clipboard.SetText(st); } catch { }
                        SendKeysSmart("Ctrl+V");
                    });
                    return;
                }

                if (it.Type == "b64" || it.Type == "urlc")
                {
                    string src = "";
                    try { if (Clipboard.ContainsText()) src = Clipboard.GetText(); } catch { }
                    if (src.Length == 0)
                    {
                        if (notify != null) notify("剪贴板里没有文字");
                        return;
                    }
                    string err;
                    string outp = (it.Type == "b64")
                        ? SmallTools.Base64(it.Target, src, out err)
                        : SmallTools.UrlCode(it.Target, src, out err);
                    if (outp == null)
                    {
                        if (notify != null) notify(err);
                        return;
                    }
                    try { Clipboard.SetText(outp); } catch { }
                    if (notify != null) notify(it.Target == "dec" ? "已解码" : "已编码");
                    return;
                }

                if (it.Type == "hash" || it.Type == "imgzip")
                {
                    bool isZip = (it.Type == "imgzip");
                    string f = SmallTools.PickFile(
                        isZip ? "图片 (*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp)|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp" : "所有文件 (*.*)|*.*",
                        isZip ? "选一张要压缩的图片" : "选一个要算哈希的文件");
                    if (f == null) return;
                    if (isZip)
                    {
                        int edge = 1920;
                        try { if (it.Target.Trim().Length > 0) edge = int.Parse(it.Target.Trim()); }
                        catch { }
                        string ze;
                        string zr = SmallTools.ZipImage(f, edge, out ze);
                        if (zr == null) { if (notify != null) notify(ze); return; }
                        try { Clipboard.SetText(zr); } catch { }
                        if (notify != null) notify(zr);
                    }
                    else
                    {
                        string he;
                        string hr = SmallTools.HashFile(f, it.Target, out he);
                        if (hr == null) { if (notify != null) notify(he); return; }
                        try { Clipboard.SetText(hr); } catch { }
                        if (notify != null) notify(Shorten(hr));
                    }
                    return;
                }

                if (it.Type == "topmost")
                {
                    // 用呼出圆盘时记下的那个窗口，而不是此刻的前台窗口
                    // （圆盘一显示，前台可能已经变成圆盘自己了）
                    IntPtr h = win;
                    if (h == IntPtr.Zero) h = Native.GetForegroundWindow();
                    string tr = SmallTools.ToggleTopmost(h);
                    if (tr != null && notify != null) notify(tr);
                    return;
                }

                string target = Environment.ExpandEnvironmentVariables(it.Target);

                if (it.Type == "cmd")
                {
                    ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c " + it.Target);
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    psi.WindowStyle = ProcessWindowStyle.Hidden;
                    SetWorkDir(psi, FirstToken(it.Target));
                    Process.Start(psi);
                    return;
                }

                if (it.Type == "app" && !string.IsNullOrEmpty(it.Args))
                {
                    ProcessStartInfo pa = new ProcessStartInfo(target);
                    pa.UseShellExecute = true;
                    pa.Arguments = it.Args;
                    SetWorkDir(pa, target);
                    BringUp(Process.Start(pa));
                    return;
                }

                ProcessStartInfo si = new ProcessStartInfo(target);
                si.UseShellExecute = true;
                SetWorkDir(si, target);
                BringUp(Process.Start(si));
            }
            catch (Exception ex)
            {
                if (notify != null) notify("打开失败：" + ex.Message);
            }
        }

        // 拉起外部程序/网址后，等主窗口起来再把它提到前台，避免被当前窗口压在后面看不到
        // 慢启动程序首轮可能还没主窗口句柄，分多轮短轮询，取到即前置，最多等约 1.2s
        static void BringUp(Process p)
        {
            if (p == null) return;
            int tries = 0;
            Action step = null;
            step = delegate
            {
                try
                {
                    p.Refresh();
                    IntPtr h = p.MainWindowHandle;
                    if (h == IntPtr.Zero && tries == 0) { p.WaitForInputIdle(1500); p.Refresh(); h = p.MainWindowHandle; }
                    if (h != IntPtr.Zero) { Native.ForceForeground(h); return; }
                    if (++tries < 5) Delay(250, step);
                }
                catch { }
            };
            Delay(200, step);
        }
    }

    // ========================= 屏幕框选（截图用） =========================
    // 做法：先把整个屏幕拍下来当背景，再在全屏窗口上把选中区域以外的地方压暗。
    // 这样不需要任何透明窗口的技巧，多显示器、缩放下都稳。
    public class CaptureOverlay : Form
    {
        Bitmap shot;              // 整屏快照
        Rectangle vscreen;        // 虚拟屏（多显示器合成后的大矩形）
        Point anchor;
        bool dragging;
        Rectangle sel = Rectangle.Empty;
        public Bitmap Picked;     // 框选结果（外界负责 Dispose）

        public CaptureOverlay()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Cursor = Cursors.Cross;
            vscreen = SystemInformation.VirtualScreen;
            Bounds = vscreen;
            shot = new Bitmap(vscreen.Width, vscreen.Height);
            using (Graphics g = Graphics.FromImage(shot))
                g.CopyFromScreen(vscreen.Left, vscreen.Top, 0, 0, vscreen.Size, CopyPixelOperation.SourceCopy);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.DrawImageUnscaled(shot, 0, 0);
            using (SolidBrush dim = new SolidBrush(Color.FromArgb(130, 0, 0, 0)))
            {
                if (sel.Width <= 0 || sel.Height <= 0)
                {
                    g.FillRectangle(dim, ClientRectangle);
                    DrawTip(g, "按住左键拖一个框，把要识别的文字圈起来　·　右键或 Esc 取消");
                }
                else
                {
                    g.FillRectangle(dim, 0, 0, ClientSize.Width, sel.Top);
                    g.FillRectangle(dim, 0, sel.Bottom, ClientSize.Width, ClientSize.Height - sel.Bottom);
                    g.FillRectangle(dim, 0, sel.Top, sel.Left, sel.Height);
                    g.FillRectangle(dim, sel.Right, sel.Top, ClientSize.Width - sel.Right, sel.Height);
                    using (Pen pen = new Pen(Color.FromArgb(0, 195, 255), 2))
                        g.DrawRectangle(pen, sel);
                    string info = sel.Width + " × " + sel.Height;
                    using (Font f = new Font("Microsoft YaHei UI", 9f))
                    {
                        Size sz = TextRenderer.MeasureText(info, f);
                        Rectangle box = new Rectangle(sel.Left, sel.Top - sz.Height - 8, sz.Width + 12, sz.Height + 4);
                        if (box.Top < 0) box.Y = sel.Bottom + 6;
                        using (SolidBrush bg = new SolidBrush(Color.FromArgb(200, 0, 0, 0)))
                            g.FillRectangle(bg, box);
                        TextRenderer.DrawText(g, info, f, box, Color.White,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    }
                }
            }
        }

        void DrawTip(Graphics g, string text)
        {
            using (Font f = new Font("Microsoft YaHei UI", 11f))
            {
                Size sz = TextRenderer.MeasureText(text, f);
                Rectangle box = new Rectangle((ClientSize.Width - sz.Width) / 2 - 20,
                    (ClientSize.Height - sz.Height) / 2 - 16, sz.Width + 40, sz.Height + 32);
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(215, 18, 20, 26)))
                using (Pen p = new Pen(Color.FromArgb(90, 0, 195, 255)))
                {
                    g.FillRectangle(bg, box);
                    g.DrawRectangle(p, box);
                }
                TextRenderer.DrawText(g, text, f, box, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }

        static Rectangle Norm(Point a, Point b)
        {
            int x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y);
            return new Rectangle(x, y, Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { DialogResult = DialogResult.Cancel; Close(); return; }
            if (e.Button != MouseButtons.Left) return;
            dragging = true;
            anchor = e.Location;
            sel = new Rectangle(anchor.X, anchor.Y, 0, 0);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!dragging) return;
            sel = Norm(anchor, e.Location);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!dragging) return;
            dragging = false;
            if (sel.Width < 6 || sel.Height < 6) { DialogResult = DialogResult.Cancel; Close(); return; }
            try { Picked = shot.Clone(sel, shot.PixelFormat); } catch { Picked = null; }
            DialogResult = Picked != null ? DialogResult.OK : DialogResult.Cancel;
            Close();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (shot != null) { shot.Dispose(); shot = null; }
        }
    }

    // ========================= 办公小工具 =========================
    // 全部只用 Windows 自带的能力，不引任何第三方库：
    //   截图取字 = 系统 OCR（跑在独立小程序里，用完即退，主程序内存不涨）
    //   时间戳 / Base64 / URL / 哈希 / 置顶 / 压图 = 纯代码
    public static class SmallTools
    {
        // ---------- 截图取字 ----------
        // 返回识别到的文字；取消或失败返回 null，原因写在 msg 里
        public static string CaptureAndOcr(string mode, out string msg)
        {
            msg = "";
            Bitmap picked = null;
            using (CaptureOverlay cv = new CaptureOverlay())
            {
                if (cv.ShowDialog() != DialogResult.OK) return null;
                picked = cv.Picked;
                cv.Picked = null;
            }
            if (picked == null) return null;

            string img = null, txt = null;
            try
            {
                img = Path.Combine(Path.GetTempPath(), "yibu_ocr_" + Guid.NewGuid().ToString("N") + ".png");
                txt = img + ".txt";
                // 外面留一圈白边：贴着边界的字容易被切掉认不出
                using (Bitmap padded = Pad(picked, 14)) padded.Save(img, ImageFormat.Png);
            }
            catch (Exception ex) { msg = "截图保存失败：" + ex.Message; return null; }
            finally { picked.Dispose(); }

            try
            {
                string exe;
                try { exe = OcrHelperPath(); }
                catch (Exception ex) { msg = "识别组件出错：" + ex.Message; return null; }
                if (exe == null) { msg = "缺少识别组件"; return null; }

                ProcessStartInfo psi = new ProcessStartInfo(exe);
                psi.Arguments = "\"" + img + "\" \"" + txt + "\" " + mode;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process p = Process.Start(psi);
                if (!p.WaitForExit(12000))
                {
                    try { p.Kill(); } catch { }
                    msg = "识别超时";
                    return null;
                }
                string text = File.Exists(txt) ? File.ReadAllText(txt, Encoding.UTF8) : "";
                if (text.StartsWith("ERR:")) { msg = text.Substring(4); return null; }
                text = text.Trim();
                if (text.Length == 0) { msg = "没认出文字"; return null; }
                return text;
            }
            catch (Exception ex) { msg = "识别失败：" + ex.Message; return null; }
            finally
            {
                try { if (img != null) File.Delete(img); } catch { }
                try { if (txt != null) File.Delete(txt); } catch { }
            }
        }

        static Bitmap Pad(Bitmap src, int pad)
        {
            Bitmap b = new Bitmap(src.Width + pad * 2, src.Height + pad * 2);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(Color.White);
                g.DrawImageUnscaled(src, pad, pad);
            }
            return b;
        }

        // 识别组件是内嵌在主程序里的，第一次用到时释放到本地数据目录
        static string OcrHelperPath()
        {
            Stream s = typeof(SmallTools).Assembly.GetManifestResourceStream("yibuOcr.exe");
            if (s == null) return null;
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "一步", "bin");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string exe = Path.Combine(dir, "yibuOcr.exe");

                bool same = false;
                try { same = File.Exists(exe) && new FileInfo(exe).Length == s.Length; } catch { }
                if (same) return exe;

                string tmp = exe + ".new";
                using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                {
                    byte[] buf = new byte[8192];
                    int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0) fs.Write(buf, 0, n);
                }
                try { if (File.Exists(exe)) File.Delete(exe); } catch { }
                File.Move(tmp, exe);
                return exe;
            }
            finally { s.Dispose(); }
        }

        // ---------- 时间戳 ----------
        public static string Stamp(string fmt)
        {
            if (string.IsNullOrEmpty(fmt)) fmt = "yyyy-MM-dd HH:mm:ss";
            try { return DateTime.Now.ToString(fmt); }
            catch { return DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"); }
        }

        // ---------- Base64 ----------
        public static string Base64(string mode, string input, out string err)
        {
            err = null;
            try
            {
                if (mode == "dec")
                {
                    string t = input.Replace("\r", "").Replace("\n", "").Replace(" ", "").Replace("\t", "");
                    return Encoding.UTF8.GetString(Convert.FromBase64String(t));
                }
                return Convert.ToBase64String(Encoding.UTF8.GetBytes(input));
            }
            catch (Exception ex) { err = "Base64 解码失败（内容不是有效的 Base64）：" + ex.Message; return null; }
        }

        // ---------- URL 编解码 ----------
        public static string UrlCode(string mode, string input, out string err)
        {
            err = null;
            try
            {
                if (mode == "dec") return Uri.UnescapeDataString(input.Replace("+", " "));
                return Uri.EscapeDataString(input);
            }
            catch (Exception ex) { err = "URL 解码失败：" + ex.Message; return null; }
        }

        // ---------- 文件哈希 ----------
        public static string HashFile(string path, string alg, out string err)
        {
            err = null;
            try
            {
                HashAlgorithm h;
                string name;
                if (alg == "md5") { h = MD5.Create(); name = "MD5"; }
                else if (alg == "sha1") { h = SHA1.Create(); name = "SHA1"; }
                else { h = SHA256.Create(); name = "SHA256"; }
                using (h)
                using (FileStream fs = File.OpenRead(path))
                {
                    byte[] d = h.ComputeHash(fs);
                    StringBuilder sb = new StringBuilder(d.Length * 2);
                    for (int i = 0; i < d.Length; i++) sb.Append(d[i].ToString("x2"));
                    return name + "  " + sb.ToString();
                }
            }
            catch (Exception ex) { err = "算哈希失败：" + ex.Message; return null; }
        }

        // ---------- 窗口置顶开关 ----------
        // 当前被「一步」钉住的窗口。同一时间只允许一个：
        // 钉住新窗口时，上一个自动松开。
        // 另外不能靠 GetForegroundWindow 判断该取消谁 —— 圆盘一出来，前台窗口
        // 可能就是圆盘自己，第二次点会变成"给圆盘置顶"，用户看到的则是原来那个
        // 窗口一直取消不掉。所以用呼出圆盘时记下的那个窗口。
        static IntPtr topPinned;

        public static string ToggleTopmost(IntPtr h)
        {
            // 记录里的窗口关掉了、或被别的工具解掉置顶 → 记录作废
            if (topPinned != IntPtr.Zero)
            {
                if (!Native.IsWindow(topPinned) ||
                    (Native.GetWindowLong(topPinned, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) == 0)
                    topPinned = IntPtr.Zero;
            }

            if (h == IntPtr.Zero) return "没找到窗口";
            if (IsOwnWindow(h)) return "不能钉「一步」自己";

            bool isTop = (Native.GetWindowLong(h, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) != 0;

            // 点的就是那个已经置顶的窗口 → 取消
            if (topPinned == h || isTop)
            {
                Native.SetWindowPos(h, Native.HWND_NOTOPMOST, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                if (topPinned == h) topPinned = IntPtr.Zero;
                return "已取消置顶";
            }

            // 钉新的之前，先把上一个松开：同一时间只留一个置顶窗口
            bool released = false;
            if (topPinned != IntPtr.Zero)
            {
                Native.SetWindowPos(topPinned, Native.HWND_NOTOPMOST, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                topPinned = IntPtr.Zero;
                released = true;
            }

            Native.SetWindowPos(h, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            topPinned = h;
            return released ? "已置顶（上一个已松开）" : "已置顶";
        }

        static bool IsOwnWindow(IntPtr h)
        {
            try
            {
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                return pid == (uint)Process.GetCurrentProcess().Id;
            }
            catch { return false; }
        }

        // ---------- 图片压缩 ----------
        public static string ZipImage(string path, int maxEdge, out string err)
        {
            err = null;
            try
            {
                if (maxEdge <= 0) maxEdge = 1920;
                string dir = Path.GetDirectoryName(path);
                string name = Path.GetFileNameWithoutExtension(path);
                string outp = Path.Combine(dir, name + "_压缩.jpg");
                int i = 2;
                while (File.Exists(outp)) { outp = Path.Combine(dir, name + "_压缩" + i + ".jpg"); i++; }

                int nw, nh;
                using (Image src = Image.FromFile(path))
                {
                    int w = src.Width, h = src.Height;
                    double k = 1.0;
                    if (w > maxEdge || h > maxEdge) k = Math.Min((double)maxEdge / w, (double)maxEdge / h);
                    nw = Math.Max(1, (int)Math.Round(w * k));
                    nh = Math.Max(1, (int)Math.Round(h * k));
                    using (Bitmap b = new Bitmap(nw, nh))
                    {
                        using (Graphics g = Graphics.FromImage(b))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.DrawImage(src, 0, 0, nw, nh);
                        }
                        SaveJpeg(b, outp, 85L);
                    }
                }
                long before = new FileInfo(path).Length;
                long after = new FileInfo(outp).Length;
                return "已压缩 " + Kb(before) + " → " + Kb(after);
            }
            catch (Exception ex) { err = "压缩失败：" + ex.Message; return null; }
        }

        static string Kb(long n)
        {
            if (n >= 1048576) return (n / 1048576.0).ToString("0.0") + " MB";
            return (n / 1024).ToString("0") + " KB";
        }

        static void SaveJpeg(Bitmap b, string path, long quality)
        {
            ImageCodecInfo jpg = null;
            foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders())
                if (c.FormatID == ImageFormat.Jpeg.Guid) { jpg = c; break; }
            if (jpg == null) { b.Save(path, ImageFormat.Jpeg); return; }
            using (EncoderParameters ps = new EncoderParameters(1))
            {
                ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                b.Save(path, jpg, ps);
            }
        }

        // ---------- 挑一个文件：优先用剪贴板里复制过的文件 ----------
        public static string PickFile(string filter, string title)
        {
            try
            {
                if (Clipboard.ContainsFileDropList())
                {
                    System.Collections.Specialized.StringCollection fs = Clipboard.GetFileDropList();
                    if (fs.Count > 0) return fs[0];
                }
                if (Clipboard.ContainsText())
                {
                    string t = Clipboard.GetText().Trim().Trim('"');
                    if (t.Length > 2 && File.Exists(t)) return t;
                }
            }
            catch { }
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = filter;
                d.Title = title;
                d.CheckFileExists = true;
                if (d.ShowDialog() != DialogResult.OK) return null;
                return d.FileName;
            }
        }
    }

    // ========================= 录快捷键的按钮 =========================
    public class KeyBox : Button
    {
        public string Value = "";
        bool capturing;

        // ---- 录入时临时挂一个低级键盘钩子：这样 Win 组合也能被完整吃下来，
        //      系统不会因为按下 Win 而弹开始菜单 / 剪贴板面板，字母键也一定到得了我们手里。
        const int WH_KEYBOARD_LL = 13;
        static IntPtr hook = IntPtr.Zero;
        static Native.LowLevelKeyboardProc hookProc;
        static KeyBox active;
        static bool winDown, ctrlDown, altDown, shiftDown;
        internal static int DebugHits;
        Timer poll;              // 轮询兜底：钩子若被安全软件挡掉，靠它也能把键读出来
        int pollStart, lostAt;

        public KeyBox()
        {
            TextAlign = ContentAlignment.MiddleLeft;
            FlatStyle = FlatStyle.Flat;
            UseVisualStyleBackColor = false;
            FlatAppearance.BorderColor = Color.FromArgb(0, 200, 220);
            BackColor = Color.FromArgb(18, 30, 44);
            ForeColor = Color.FromArgb(120, 245, 255);
            Click += delegate { StartCapture(); };
        }

        public void ShowValue()
        {
            BackColor = Color.FromArgb(18, 30, 44);
            ForeColor = Color.FromArgb(120, 245, 255);
            if (string.IsNullOrEmpty(Value)) Text = "  点这里，然后按组合键";
            else Text = "  " + Value;
        }

        void StartCapture()
        {
            capturing = true;
            active = this;
            winDown = ctrlDown = altDown = shiftDown = false;
            Text = "  现在按键……（Esc 取消）";
            BackColor = Color.FromArgb(30, 60, 80);
            Focus();
            Install();
            StartPoll();
        }

        void StopCapture()
        {
            capturing = false;
            active = null;
            Uninstall();
            StopPoll();
            ShowValue();
        }

        void StartPoll()
        {
            if (poll == null)
            {
                poll = new Timer();
                poll.Interval = 25;
                poll.Tick += PollTick;
            }
            pollStart = Environment.TickCount;
            lostAt = 0;
            poll.Start();
        }

        void StopPoll()
        {
            if (poll != null) poll.Stop();
        }

        static int[] pollKeys;

        static int[] PollKeys()
        {
            if (pollKeys != null) return pollKeys;
            List<int> l = new List<int>();
            for (int v = 0x41; v <= 0x5A; v++) l.Add(v);          // A-Z
            for (int v = 0x30; v <= 0x39; v++) l.Add(v);          // 0-9
            for (int v = 0x70; v <= 0x7B; v++) l.Add(v);          // F1-F12
            int[] extra = new int[] {
                0x20, 0x0D, 0x09, 0x08, 0x1B,
                0x25, 0x26, 0x27, 0x28, 0x24, 0x23, 0x21, 0x22, 0x2D, 0x2E,
                0xBA, 0xBB, 0xBC, 0xBD, 0xBE, 0xBF, 0xC0, 0xDB, 0xDC, 0xDD, 0xDE
            };
            for (int i = 0; i < extra.Length; i++) l.Add(extra[i]);
            pollKeys = l.ToArray();
            return pollKeys;
        }

        void PollTick(object sender, EventArgs e)
        {
            if (!capturing) { StopPoll(); return; }

            // 焦点被抢走（比如钩子没生效、按 Win 弹了开始菜单）后还留 1.2 秒继续读键，
            // 超过就当成"用户不要录了"自动结束
            if (lostAt != 0 && Environment.TickCount - lostAt > 1200) { StopCapture(); return; }
            if (Environment.TickCount - pollStart < 220) return;

            bool w = (Native.GetAsyncKeyState(0x5B) & 0x8000) != 0 || (Native.GetAsyncKeyState(0x5C) & 0x8000) != 0;
            bool c = (Native.GetAsyncKeyState(0x11) & 0x8000) != 0;
            bool a = (Native.GetAsyncKeyState(0x12) & 0x8000) != 0;
            bool s = (Native.GetAsyncKeyState(0x10) & 0x8000) != 0;

            int hit = 0;
            int[] keys = PollKeys();
            for (int i = 0; i < keys.Length; i++)
            {
                if ((Native.GetAsyncKeyState(keys[i]) & 0x8000) != 0) { hit = keys[i]; break; }
            }
            if (hit == 0) return;
            if (hit == 0x1B) { StopCapture(); return; }

            List<string> parts = new List<string>();
            if (c) parts.Add("Ctrl");
            if (a) parts.Add("Alt");
            if (s) parts.Add("Shift");
            if (w) parts.Add("Win");
            string name = Hotkey.VkName((uint)hit);
            if (name.Length == 0) name = ((Keys)hit).ToString();
            parts.Add(name);
            Value = string.Join("+", parts.ToArray());
            StopCapture();
        }

        void Install()
        {
            if (hook != IntPtr.Zero) return;
            try
            {
                hookProc = HookProc;
                hook = Native.SetWindowsHookEx(WH_KEYBOARD_LL, hookProc, Native.GetModuleHandle(null), 0);
            }
            catch { hook = IntPtr.Zero; }
            if (hook == IntPtr.Zero) hookProc = null;
        }

        void Uninstall()
        {
            if (hook != IntPtr.Zero)
            {
                try { Native.UnhookWindowsHookEx(hook); } catch { }
                hook = IntPtr.Zero;
            }
            hookProc = null;
        }

        // 钩子失败时的兜底（没有 Win 组合）
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (hook != IntPtr.Zero || !capturing) return base.ProcessCmdKey(ref msg, keyData);
            if (msg.Msg != 0x0100 && msg.Msg != 0x0104) return base.ProcessCmdKey(ref msg, keyData);

            Keys k = keyData & ~(Keys.Control | Keys.Alt | Keys.Shift);
            if (k == Keys.ControlKey || k == Keys.ShiftKey || k == Keys.Menu || k == Keys.LWin || k == Keys.RWin)
                return true;
            if (k == Keys.Escape) { StopCapture(); return true; }

            List<string> parts = new List<string>();
            if ((keyData & Keys.Control) == Keys.Control) parts.Add("Ctrl");
            if ((keyData & Keys.Alt) == Keys.Alt) parts.Add("Alt");
            if ((keyData & Keys.Shift) == Keys.Shift) parts.Add("Shift");
            if ((Native.GetAsyncKeyState(0x5B) & 0x8000) != 0 || (Native.GetAsyncKeyState(0x5C) & 0x8000) != 0)
                parts.Add("Win");
            string name = Hotkey.VkName((uint)k);
            if (name.Length == 0) name = k.ToString();
            parts.Add(name);
            Value = string.Join("+", parts.ToArray());
            capturing = false;
            ShowValue();
            return true;
        }

        static IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            DebugHits++;
            if (nCode < 0) return Native.CallNextHookEx(hook, nCode, wParam, lParam);

            int msg = wParam.ToInt32();
            bool down = (msg == 0x0100 || msg == 0x0104);   // WM_KEYDOWN / WM_SYSKEYDOWN
            bool up = (msg == 0x0101 || msg == 0x0105);     // WM_KEYUP   / WM_SYSKEYUP

            if (down || up)
            {
                uint vk = 0;
                try
                {
                    Native.KBDLLHOOKSTRUCT kb = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                    vk = kb.vkCode;
                }
                catch { }

                // 修饰键：记状态，不结束录入
                if (vk == 0x5B || vk == 0x5C) { winDown = down; return (IntPtr)1; }
                if (vk == 0x11 || vk == 0xA2 || vk == 0xA3) { ctrlDown = down; return (IntPtr)1; }
                if (vk == 0x12 || vk == 0xA4 || vk == 0xA5) { altDown = down; return (IntPtr)1; }
                if (vk == 0x10 || vk == 0xA0 || vk == 0xA1) { shiftDown = down; return (IntPtr)1; }
                if (vk == 0x5D) return (IntPtr)1;   // 右键菜单键也吃掉

                if (down && active != null)
                {
                    if (vk == 0x1B) { active.StopCapture(); return (IntPtr)1; }   // Esc 取消

                    List<string> parts = new List<string>();
                    if (ctrlDown) parts.Add("Ctrl");
                    if (altDown) parts.Add("Alt");
                    if (shiftDown) parts.Add("Shift");
                    if (winDown) parts.Add("Win");

                    string name = Hotkey.VkName(vk);
                    if (name.Length == 0) name = ((Keys)vk).ToString();
                    if (name == "None" || name.Length == 0) return (IntPtr)1;
                    parts.Add(name);

                    active.Value = string.Join("+", parts.ToArray());
                    active.StopCapture();
                }
                return (IntPtr)1;   // 录入期间一律吃掉，系统那边什么都收不到
            }

            return Native.CallNextHookEx(hook, nCode, wParam, lParam);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            // 不立刻停：按 Win 有可能把开始菜单弹出来抢走焦点，那时还要能把后面的 V 读进来。
            // 真正的"用户不要录了"交给轮询里 1.2 秒的宽限去判。
            if (capturing) lostAt = Environment.TickCount;
        }

        protected override void Dispose(bool disposing)
        {
            if (active == this) StopCapture();
            if (poll != null) { StopPoll(); poll.Dispose(); poll = null; }
            base.Dispose(disposing);
        }
    }

    // ========================= 一个极简的文本输入小窗（手填快捷键之类用） =========================
    public class InputDlg : Form
    {
        TextBox box;
        public string Value = "";

        public InputDlg(string title, string hint, string init)
        {
            Text = title;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Dpi.Px(470), Dpi.Px(168));
            BackColor = Skin.Win;
            ForeColor = Skin.TextMain;

            Label l = new Label();
            l.Text = hint;
            l.SetBounds(Dpi.Px(18), Dpi.Px(14), Dpi.Px(434), Dpi.Px(42));
            l.ForeColor = Skin.TextSub;
            l.Font = new Font("Microsoft YaHei UI", 8.5f);
            Controls.Add(l);

            box = new TextBox();
            box.SetBounds(Dpi.Px(18), Dpi.Px(62), Dpi.Px(434), Dpi.Px(26));
            box.Text = init == null ? "" : init;
            Controls.Add(box);

            Button ok = new Button();
            ok.Text = "确定";
            ok.SetBounds(Dpi.Px(290), Dpi.Px(112), Dpi.Px(76), Dpi.Px(30));
            ok.Click += delegate { Value = box.Text.Trim(); DialogResult = DialogResult.OK; Close(); };
            Controls.Add(ok);

            Button no = new Button();
            no.Text = "取消";
            no.SetBounds(Dpi.Px(376), Dpi.Px(112), Dpi.Px(76), Dpi.Px(30));
            no.DialogResult = DialogResult.Cancel;
            Controls.Add(no);

            AcceptButton = ok;
            CancelButton = no;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Skin.Apply(this);
            Skin.FrontOnce(this);
            box.Focus();
            box.SelectAll();
        }

        public static string Ask(IWin32Window owner, string title, string hint, string init)
        {
            using (InputDlg d = new InputDlg(title, hint, init))
            {
                if (d.ShowDialog(owner) == DialogResult.OK) return d.Value;
            }
            return null;
        }
    }

    // ========================= 添加 / 编辑一个圆盘按钮 =========================
    // ========================= 设置界面暗色皮肤 =========================
    public static class Skin
    {
        public static readonly Color Win = Color.FromArgb(12, 9, 22);
        public static readonly Color Panel = Color.FromArgb(21, 16, 38);
        public static readonly Color Chip = Color.FromArgb(28, 22, 48);
        public static readonly Color Input = Color.FromArgb(17, 13, 31);
        public static readonly Color Line = Color.FromArgb(62, 48, 104);
        public static readonly Color TextMain = Color.FromArgb(228, 234, 248);
        public static readonly Color TextSub = Color.FromArgb(148, 158, 184);
        public static readonly Color Accent = Color.FromArgb(0, 216, 255);
        public static readonly Color AccentDark = Color.FromArgb(0, 74, 96);
        public static readonly Color Hover = Color.FromArgb(44, 34, 74);

        // 打开时一次性提到前台：只在出现的这一刻前置，不做永久置顶；用户再点别的软件，别的窗口正常盖上来。
        public static void FrontOnce(Form f)
        {
            if (f == null || f.Handle == IntPtr.Zero) return;
            Native.ForceForeground(f.Handle);
            f.Activate();
            f.BringToFront();
        }

        public static void Apply(Control root)
        {
            root.BackColor = Win;
            root.ForeColor = TextMain;
            Form f = root as Form;
            if (f != null && f.IsHandleCreated)
            {
                // Form.Icon 默认不是 null（返回系统默认那张），所以这里不做判空，直接盖掉
                try { f.Icon = LauncherApp.AppIcon32; } catch { }
                Native.DarkTitle(f.Handle);
            }
            foreach (Control c in root.Controls) ApplyOne(c);
            ApplyMenus(root);
        }

        // 右键菜单/下拉也跟着深色，避免在深色界面里弹出系统浅色块
        static void ApplyMenus(Control root)
        {
            Queue<Control> q = new Queue<Control>();
            q.Enqueue(root);
            while (q.Count > 0)
            {
                Control c = q.Dequeue();
                if (c.ContextMenuStrip != null) StyleMenu(c.ContextMenuStrip);
                foreach (Control k in c.Controls) q.Enqueue(k);
            }
        }

        static void StyleMenu(ContextMenuStrip cm)
        {
            cm.BackColor = Panel;
            cm.ForeColor = TextMain;
            foreach (ToolStripItem it in cm.Items) StyleItem(it);
        }

        static void StyleItem(ToolStripItem it)
        {
            it.BackColor = Panel;
            it.ForeColor = TextMain;
            ToolStripMenuItem mi = it as ToolStripMenuItem;
            if (mi != null)
            {
                foreach (ToolStripItem sub in mi.DropDownItems) StyleItem(sub);
            }
        }

        static void ApplyOne(Control c)
        {
            if (c is KeyBox)
            {
                // 自己已经上色了
            }
            else if (c is Label)
            {
                c.BackColor = Color.Transparent;
                c.ForeColor = (c.Font != null && c.Font.Size < 8.4f) ? TextSub : TextMain;
            }
            else if (c is TextBox)
            {
                c.BackColor = Input;
                c.ForeColor = TextMain;
                ((TextBox)c).BorderStyle = BorderStyle.FixedSingle;
            }
            else if (c is ComboBox)
            {
                ComboBox cb = (ComboBox)c;
                cb.FlatStyle = FlatStyle.Flat;
                cb.BackColor = Input;
                cb.ForeColor = TextMain;
            }
            else if (c is ListBox)
            {
                c.BackColor = Panel;
                c.ForeColor = TextMain;
                ((ListBox)c).BorderStyle = BorderStyle.None;
            }
            else if (c is ListView)
            {
                c.BackColor = Panel;
                c.ForeColor = TextMain;
            }
            else if (c is CheckBox)
            {
                c.BackColor = Color.Transparent;
                c.ForeColor = TextMain;
            }
            else if (c is Button)
            {
                Button b = (Button)c;
                bool primary = b.Text != null && b.Text.IndexOf("保存") >= 0;
                b.FlatStyle = FlatStyle.Flat;
                b.UseVisualStyleBackColor = false;
                b.BackColor = primary ? AccentDark : Chip;
                b.ForeColor = primary ? Color.FromArgb(190, 250, 255) : TextMain;
                b.FlatAppearance.BorderColor = primary ? Accent : Line;
                b.FlatAppearance.BorderSize = 1;
                b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(0, 104, 134) : Hover;
                b.FlatAppearance.MouseDownBackColor = AccentDark;
            }
            else if (c is Panel || c is GroupBox || c is TabControl)
            {
                c.BackColor = Win;
                c.ForeColor = TextMain;
            }

            if (c.HasChildren) foreach (Control k in c.Controls) ApplyOne(k);
        }
    }

    // ========================= 暗色列表 =========================
    public class NeonListView : ListView
    {
        public NeonListView()
        {
            OwnerDraw = true;
            DrawColumnHeader += delegate(object s, DrawListViewColumnHeaderEventArgs e)
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(33, 26, 56)))
                    e.Graphics.FillRectangle(b, e.Bounds);
                using (Pen p = new Pen(Color.FromArgb(70, 54, 116)))
                    e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, Font,
                    new Rectangle(e.Bounds.X + 4, e.Bounds.Y, e.Bounds.Width - 6, e.Bounds.Height),
                    Neon.Alpha(Neon.Cyan, 210),
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
            };
            DrawItem += delegate { };
            DrawSubItem += delegate(object s, DrawListViewSubItemEventArgs e)
            {
                Color bg;
                if (e.Item.Selected) bg = Color.FromArgb(38, 68, 104);
                else bg = (e.ItemIndex % 2 == 0) ? Color.FromArgb(21, 16, 38) : Color.FromArgb(25, 19, 45);
                using (SolidBrush b = new SolidBrush(bg))
                    e.Graphics.FillRectangle(b, e.Bounds);
                TextRenderer.DrawText(e.Graphics, e.SubItem.Text, Font,
                    new Rectangle(e.Bounds.X + 4, e.Bounds.Y, e.Bounds.Width - 6, e.Bounds.Height),
                    e.Item.Selected ? Color.White : Neon.Text,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left
                    | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
        }
    }

    // ========================= 常用动作模板 =========================
    // 全部在本机完成，不依赖 Quicker 之类的第三方软件
    public class TemplateForm : Form
    {
        public string OutLabel, OutIcon, OutType, OutTarget;

        class T
        {
            public string Label, Icon, Type, Target, Note;
            public T(string l, string ic, string t, string g, string n)
            {
                Label = l; Icon = ic; Type = t; Target = g; Note = n;
            }
            public override string ToString() { return Label + "    ·  " + Note; }
        }

        ListBox list;
        List<T> all = new List<T>();
        Button ok;
        Font fontIcon, fontNote;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (fontIcon != null) { fontIcon.Dispose(); fontIcon = null; }
                if (fontNote != null) { fontNote.Dispose(); fontNote = null; }
            }
            base.Dispose(disposing);
        }

        void ListDraw(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= list.Items.Count) return;
            T t = list.Items[e.Index] as T;
            if (t == null) return;

            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (SolidBrush bg = new SolidBrush(sel ? Skin.AccentDark : Skin.Panel))
                e.Graphics.FillRectangle(bg, e.Bounds);

            int pad = Dpi.Px(6);
            int ih = e.Bounds.Height;
            Rectangle ir = new Rectangle(e.Bounds.X + pad, e.Bounds.Y, Dpi.Px(22), ih);
            using (SolidBrush b2 = new SolidBrush(Neon.Text))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                e.Graphics.DrawString(t.Icon, fontIcon, b2, ir, sf);
            }

            int noteW = Dpi.Px(58);
            Rectangle tr = new Rectangle(ir.Right + pad, e.Bounds.Y,
                e.Bounds.Width - ir.Width - noteW - pad * 3 - Dpi.Px(8), ih);
            TextRenderer.DrawText(e.Graphics, t.Label, list.Font, tr, sel ? Color.White : Skin.TextMain,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);

            Rectangle rr = new Rectangle(e.Bounds.Right - noteW - pad, e.Bounds.Y, noteW, ih);
            TextRenderer.DrawText(e.Graphics, t.Note, fontNote, rr, Skin.TextSub,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPrefix);
        }

        void Add(string l, string ic, string t, string g, string n)
        {
            all.Add(new T(l, ic, t, g, n));
        }

        public TemplateForm()
        {
            Text = "常用动作 · 挑一个";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = false;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 9f);
            ClientSize = new Size(Dpi.Px(520), Dpi.Px(500));
            fontIcon = new Font(Neon.IconFamily, 11f);
            fontNote = new Font("Microsoft YaHei UI", 8f);

            Add("打开任务管理器", "🖥", "keys", "Ctrl+Shift+Esc", "系统");
            Add("显示桌面", "🪟", "keys", "Win+D", "系统");
            Add("截屏（系统截图工具）", "✂", "keys", "Win+Shift+S", "系统");
            Add("锁屏", "🔒", "cmd", "rundll32.exe user32.dll,LockWorkStation", "系统");
            Add("打开系统设置", "⚙", "cmd", "start ms-settings:", "系统");
            Add("打开资源管理器", "📁", "cmd", "explorer.exe", "系统");
            Add("打开下载文件夹", "⬇", "cmd", "explorer.exe shell:Downloads", "系统");
            Add("打开回收站", "🗑", "cmd", "explorer.exe shell:RecycleBinFolder", "系统");
            Add("打开桌面文件夹", "🖥", "cmd", "explorer.exe shell:Desktop", "系统");

            Add("复制", "📋", "keys", "Ctrl+C", "文字");
            Add("粘贴", "📌", "keys", "Ctrl+V", "文字");
            Add("粘贴为纯文本", "📄", "keys", "Ctrl+Shift+V", "文字");
            Add("剪切", "✂", "keys", "Ctrl+X", "文字");
            Add("全选", "🔤", "keys", "Ctrl+A", "文字");
            Add("撤销", "↩", "keys", "Ctrl+Z", "文字");
            Add("重做", "↪", "keys", "Ctrl+Y", "文字");
            Add("保存", "💾", "keys", "Ctrl+S", "文字");
            Add("查找", "🔍", "keys", "Ctrl+F", "文字");

            Add("新标签页", "➕", "keys", "Ctrl+T", "浏览器");
            Add("关闭当前标签", "❌", "keys", "Ctrl+W", "浏览器");
            Add("刷新", "🔄", "keys", "Ctrl+R", "浏览器");
            Add("复制当前网址", "🔗", "keys", "Ctrl+L | Ctrl+C", "浏览器");
            Add("后退", "◀", "keys", "Alt+Left", "浏览器");
            Add("前进", "▶", "keys", "Alt+Right", "浏览器");
            Add("开发者工具", "🛠", "keys", "F12", "浏览器");
            Add("打开百度", "🔎", "url", "https://www.baidu.com", "浏览器");

            Add("自动求和", "Σ", "keys", "Alt+=", "表格");
            Add("插入今天日期", "📅", "keys", "Ctrl+;", "表格");
            Add("千分位格式", "🔢", "keys", "Ctrl+Shift+1", "表格");
            Add("新建工作表", "📑", "keys", "Shift+F11", "表格");
            Add("冻结首行（Excel）", "❄", "keys", "Alt+W | F | R", "表格");

            // ---- 办公小工具：全部本机完成，不依赖任何第三方软件 ----
            Add("截图取字（OCR）", "🔤", "ocr", "", "办公");
            Add("截图转成表格", "▦", "ocrt", "", "办公");
            Add("插入当前时间", "🕐", "stamp", "yyyy-MM-dd HH:mm", "办公");
            Add("插入日期", "📆", "stamp", "yyyy-MM-dd", "办公");
            Add("Base64 编码", "🔐", "b64", "enc", "办公");
            Add("Base64 解码", "🔓", "b64", "dec", "办公");
            Add("URL 编码", "🌐", "urlc", "enc", "办公");
            Add("URL 解码", "🧭", "urlc", "dec", "办公");
            Add("文件哈希 SHA256", "#️⃣", "hash", "sha256", "办公");
            Add("文件哈希 MD5", "#️⃣", "hash", "md5", "办公");
            Add("窗口置顶开关", "📌", "topmost", "", "办公");
            Add("图片压缩（长边1920）", "🗜", "imgzip", "1920", "办公");
            Add("常用话术（客服固定回复）", "💬", "snippets", "", "话术");

            Label tip = new Label();
            tip.Text = "这些都在本机直接完成，不依赖任何别的软件。选一个点「加进圆盘」：";
            tip.SetBounds(Dpi.Px(16), Dpi.Px(12), Dpi.Px(488), Dpi.Px(20));
            tip.ForeColor = Skin.TextSub;
            tip.Font = new Font("Microsoft YaHei UI", 8.5f);
            Controls.Add(tip);

            list = new ListBox();
            list.SetBounds(Dpi.Px(16), Dpi.Px(38), Dpi.Px(488), Dpi.Px(390));
            list.IntegralHeight = false;
            list.DrawMode = DrawMode.OwnerDrawFixed;
            list.ItemHeight = Dpi.Px(26);
            list.BorderStyle = BorderStyle.None;
            list.Font = new Font("Microsoft YaHei UI", 9.5f);
            list.DrawItem += ListDraw;
            list.DoubleClick += OkClick;
            foreach (T t in all) list.Items.Add(t);
            if (all.Count > 0) list.SelectedIndex = 0;
            Controls.Add(list);

            ok = new Button();
            ok.Text = "加进圆盘";
            ok.SetBounds(Dpi.Px(284), Dpi.Px(442), Dpi.Px(108), Dpi.Px(36));
            ok.Click += OkClick;
            Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.SetBounds(Dpi.Px(400), Dpi.Px(442), Dpi.Px(104), Dpi.Px(36));
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);
            CancelButton = cancel;

            Shown += delegate { Skin.Apply(this); Skin.FrontOnce(this); };
        }

        void OkClick(object sender, EventArgs e)
        {
            T t = list.SelectedItem as T;
            if (t == null) return;
            OutLabel = t.Label;
            OutIcon = t.Icon;
            OutType = t.Type;
            OutTarget = t.Target;
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    // ========================= 常用话术弹窗 =========================
    // 圆盘上只放一个「常用话术」入口；点进来后按顶部标签页分类，单击条目直接复制并粘回原窗口。
    // 窗口用完即关即 Dispose，不驻留、不建后台线程/定时器/数据库。
    public class SnippetForm : Form
    {
        readonly SnippetBook book;
        readonly IntPtr targetWindow;

        TabControl tabs;
        ListBox list;
        Label emptyTip;
        Font titleFont, noteFont;
        bool closing;
        bool everActivated;          // 窗口是否真正激活过，避免刚弹出时的焦点抖动误关
        DateTime shownAt = DateTime.MinValue;

        public SnippetForm(SnippetBook book, IntPtr target)
        {
            this.book = book ?? new SnippetBook();
            targetWindow = target;

            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.Manual;   // 手动定位到鼠标附近，不居中
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = false;   // 只在弹出这一刻前置，不做永久置顶；点别的软件可正常切走
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 10f);
            ClientSize = new Size(Dpi.Px(380), Dpi.Px(300));
            KeyPreview = true;

            titleFont = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
            noteFont = new Font("Microsoft YaHei UI", 9.5f);

            tabs = new TabControl();
            tabs.SetBounds(Dpi.Px(10), Dpi.Px(8), Dpi.Px(360), Dpi.Px(30));
            tabs.Alignment = TabAlignment.Top;
            tabs.SelectedIndexChanged += delegate { Relist(); };
            Controls.Add(tabs);

            list = new ListBox();
            list.IntegralHeight = false;
            list.DrawMode = DrawMode.OwnerDrawFixed;
            list.ItemHeight = Dpi.Px(52);
            list.BorderStyle = BorderStyle.None;
            list.DrawItem += ListDraw;
            list.DoubleClick += delegate { Pick(); };
            list.Click += delegate { Pick(); };
            Controls.Add(list);

            emptyTip = new Label();
            emptyTip.ForeColor = Skin.TextSub;
            emptyTip.Font = new Font("Microsoft YaHei UI", 9.5f);
            emptyTip.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(emptyTip);

            BuildTabs();
            Relist();
            PositionNearCursor();

            Shown += delegate
            {
                Skin.Apply(this);
                shownAt = DateTime.Now;
                Native.ForceForeground(Handle);
                Activate();
                BringToFront();
                Focus();
                list.Focus();
            };
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            everActivated = true;
        }

        // 没选话术就点到别的窗口/桌面/任务栏：弹窗失去激活，直接自己关掉。
        // 不能让它压在后台——那样 ModalOpen 一直卡住，圆盘再次呼出会被拦截不生效。
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (closing) return;
            if (!everActivated) return;
            if (shownAt != DateTime.MinValue && (DateTime.Now - shownAt).TotalMilliseconds < 220) return;  // 刚弹出的抖动不关
            Delay(30, CloseIt);
        }

        // 弹窗贴着鼠标弹出，并回收进屏幕工作区，避免被屏幕边缘裁掉
        void PositionNearCursor()
        {
            Native.POINT mp;
            if (!Native.GetCursorPos(out mp)) return;
            Screen sc = Screen.FromPoint(new Point(mp.X, mp.Y));
            Rectangle wa = sc.WorkingArea;
            int w = Width, h = Height;
            int x = mp.X + Dpi.Px(12);
            int y = mp.Y + Dpi.Px(12);
            if (x + w > wa.Right) x = mp.X - w - Dpi.Px(12);   // 右侧放不下，翻到鼠标左边
            if (y + h > wa.Bottom) y = wa.Bottom - h;
            if (x < wa.Left) x = wa.Left;
            if (y < wa.Top) y = wa.Top;
            Location = new Point(x, y);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (titleFont != null) { titleFont.Dispose(); titleFont = null; }
                if (noteFont != null) { noteFont.Dispose(); noteFont = null; }
            }
            base.Dispose(disposing);
        }

        void BuildTabs()
        {
            tabs.TabPages.Clear();
            foreach (SnippetGroup g in book.Groups)
            {
                TabPage tp = new TabPage(g.Name);
                tp.Padding = new Padding(0);
                tabs.TabPages.Add(tp);
            }
            // 列表放在标签条下面（TabControl 只占顶部标签高度，不再盖住列表）
            list.SetBounds(Dpi.Px(10), Dpi.Px(44), Dpi.Px(360), Dpi.Px(248));
            emptyTip.SetBounds(Dpi.Px(10), Dpi.Px(120), Dpi.Px(360), Dpi.Px(60));
        }

        SnippetGroup CurrentGroup()
        {
            int i = tabs.SelectedIndex;
            if (i < 0 || i >= book.Groups.Count) return null;
            return book.Groups[i];
        }

        void Relist()
        {
            list.Items.Clear();
            SnippetGroup g = CurrentGroup();
            if (g == null) return;
            foreach (SnippetEntry e in g.Entries) list.Items.Add(e);
            emptyTip.Visible = list.Items.Count == 0;
            emptyTip.Text = "这个分类还没有话术。\r\n到「设置 → 常用话术」里添加。";
        }

        void ListDraw(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= list.Items.Count) return;
            SnippetEntry e2 = list.Items[e.Index] as SnippetEntry;
            if (e2 == null) return;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (SolidBrush bg = new SolidBrush(sel ? Skin.AccentDark : Skin.Panel))
                e.Graphics.FillRectangle(bg, e.Bounds);

            int pad = Dpi.Px(12);
            Rectangle tr = new Rectangle(e.Bounds.X + pad, e.Bounds.Y + Dpi.Px(9),
                e.Bounds.Width - pad * 2, Dpi.Px(20));
            TextRenderer.DrawText(e.Graphics, e2.Title, titleFont, tr,
                sel ? Color.White : Skin.TextMain,
                TextFormatFlags.Top | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

            string note = (e2.Body ?? "").Replace("\r\n", " ").Replace("\n", " ").Trim();
            if (note.Length > 34) note = note.Substring(0, 34) + "…";
            Rectangle nr = new Rectangle(e.Bounds.X + pad, e.Bounds.Y + Dpi.Px(30),
                e.Bounds.Width - pad * 2, Dpi.Px(18));
            TextRenderer.DrawText(e.Graphics, note, noteFont, nr, Skin.TextSub,
                TextFormatFlags.Top | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { CloseIt(); e.Handled = true; return; }
            base.OnKeyDown(e);
        }

        void Pick()
        {
            if (closing) return;
            SnippetEntry e = list.SelectedItem as SnippetEntry;
            if (e == null || e.Body.Length == 0) return;
            string body = e.Body;
            CloseIt();
            // 弹窗关闭后把焦点还给原窗口，再复制 + 粘出去（沿用圆盘 text 动作的流程）
            Delay(60, delegate
            {
                if (targetWindow != IntPtr.Zero) Native.ForceForeground(targetWindow);
                Delay(60, delegate { Paste(body); });
            });
        }

        void Paste(string body)
        {
            // 静默复制 + 粘贴，不弹托盘气泡：气泡会抢焦点，导致话术没能落进原窗口输入框
            try { Clipboard.SetText(body); } catch { }
            try { Hotkey.Send("Ctrl+V"); } catch { }
        }

        void CloseIt()
        {
            if (closing) return;
            closing = true;
            try { Close(); } catch { }
        }

        static void Delay(int ms, Action a)
        {
            Timer t = new Timer();
            t.Interval = ms;
            t.Tick += delegate { t.Stop(); t.Dispose(); a(); };
            t.Start();
        }
    }

    // ========================= 常用话术管理窗 =========================
    public class SnippetManageForm : Form
    {
        SnippetBook book;
        ListBox lstGroups, lstEntries;
        TextBox txtGroup, txtTitle, txtBody;
        Button bGNew, bGDel, bGUp, bGDn;
        Button bENew, bEDel, bEUp, bEDn;
        int curGroup = -1, curEntry = -1;
        bool loading;
        bool busy;   // 事件重入锁：刷新过程中挡住再次进入事件，杜绝事件来回触发把栈吃满

        public SnippetManageForm()
        {
            Text = "常用话术管理";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = false;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 9f);
            ClientSize = new Size(Dpi.Px(720), Dpi.Px(520));
            loading = true;

            try { book = SnippetStore.Load(SnippetStore.FilePath()); }
            catch { book = new SnippetBook(); }
            if (book.Groups.Count == 0) book.Groups.Add(new SnippetGroup { Name = "售前咨询" });

            Label lg = new Label();
            lg.Text = "分类";
            lg.SetBounds(Dpi.Px(18), Dpi.Px(16), Dpi.Px(120), Dpi.Px(18));
            Controls.Add(lg);

            lstGroups = new ListBox();
            lstGroups.SetBounds(Dpi.Px(18), Dpi.Px(38), Dpi.Px(190), Dpi.Px(380));
            lstGroups.IntegralHeight = false;
            lstGroups.SelectedIndexChanged += delegate { if (!loading && !busy) SafeInvoke(SelectGroup); };
            lstGroups.DoubleClick += delegate { /* 双击不做任何动作，避免默认双击行为触发重入 */ };
            Controls.Add(lstGroups);

            txtGroup = new TextBox();
            txtGroup.SetBounds(Dpi.Px(18), Dpi.Px(424), Dpi.Px(190), Dpi.Px(26));
            Controls.Add(txtGroup);

            bGNew = MkBtn("新分类", Dpi.Px(18), Dpi.Px(456), Dpi.Px(56));
            bGNew.Click += delegate { SafeInvoke(GroupNew); };
            bGDel = MkBtn("删除", Dpi.Px(78), Dpi.Px(456), Dpi.Px(46));
            bGDel.Click += delegate { SafeInvoke(GroupDel); };
            bGUp = MkBtn("↑", Dpi.Px(128), Dpi.Px(456), Dpi.Px(36));
            bGUp.Click += delegate { SafeInvoke(delegate { GroupMove(-1); }); };
            bGDn = MkBtn("↓", Dpi.Px(168), Dpi.Px(456), Dpi.Px(36));
            bGDn.Click += delegate { SafeInvoke(delegate { GroupMove(1); }); };

            Label le = new Label();
            le.Text = "话术（单击编辑，正文＝点一下复制粘贴出去的内容）";
            le.SetBounds(Dpi.Px(230), Dpi.Px(16), Dpi.Px(470), Dpi.Px(18));
            Controls.Add(le);

            lstEntries = new ListBox();
            lstEntries.SetBounds(Dpi.Px(230), Dpi.Px(38), Dpi.Px(470), Dpi.Px(180));
            lstEntries.IntegralHeight = false;
            lstEntries.SelectedIndexChanged += delegate { if (!loading && !busy) SafeInvoke(SelectEntry); };
            lstEntries.DoubleClick += delegate { /* 双击不做任何动作，避免默认双击行为触发重入 */ };
            Controls.Add(lstEntries);

            Label lt = new Label();
            lt.Text = "标题";
            lt.SetBounds(Dpi.Px(230), Dpi.Px(226), Dpi.Px(60), Dpi.Px(18));
            Controls.Add(lt);
            txtTitle = new TextBox();
            txtTitle.SetBounds(Dpi.Px(290), Dpi.Px(224), Dpi.Px(410), Dpi.Px(26));
            txtTitle.TextChanged += delegate { if (!loading && !busy) CommitEntry(); };
            Controls.Add(txtTitle);

            Label lb = new Label();
            lb.Text = "正文";
            lb.SetBounds(Dpi.Px(230), Dpi.Px(258), Dpi.Px(60), Dpi.Px(18));
            Controls.Add(lb);
            txtBody = new TextBox();
            txtBody.SetBounds(Dpi.Px(290), Dpi.Px(258), Dpi.Px(410), Dpi.Px(150));
            txtBody.Multiline = true;
            txtBody.ScrollBars = ScrollBars.Vertical;
            txtBody.AcceptsReturn = true;
            txtBody.WordWrap = true;
            txtBody.TextChanged += delegate { if (!loading && !busy) CommitEntry(); };
            Controls.Add(txtBody);

            bENew = MkBtn("＋ 加话术", Dpi.Px(230), Dpi.Px(420), Dpi.Px(92));
            bENew.Click += delegate { SafeInvoke(EntryNew); };
            bEDel = MkBtn("删除", Dpi.Px(328), Dpi.Px(420), Dpi.Px(66));
            bEDel.Click += delegate { SafeInvoke(EntryDel); };
            bEUp = MkBtn("↑", Dpi.Px(400), Dpi.Px(420), Dpi.Px(40));
            bEUp.Click += delegate { SafeInvoke(delegate { EntryMove(-1); }); };
            bEDn = MkBtn("↓", Dpi.Px(444), Dpi.Px(420), Dpi.Px(40));
            bEDn.Click += delegate { SafeInvoke(delegate { EntryMove(1); }); };

            Button bSave = MkBtn("保存", Dpi.Px(470), Dpi.Px(470), Dpi.Px(110));
            bSave.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            bSave.Click += delegate { SafeInvoke(SaveAndClose); };
            Button bCancel = MkBtn("取消", Dpi.Px(590), Dpi.Px(470), Dpi.Px(110));
            bCancel.Click += delegate { Close(); };

            ReloadGroups();
            loading = false;

            Shown += delegate { Skin.Apply(this); Skin.FrontOnce(this); };
            FormClosing += delegate { SafeInvoke(CommitGroupRename); };
        }

        // 事件统一走这里：忙时直接退回，异常写日志，绝不让一次交互把整程序带崩
        void SafeInvoke(Action a)
        {
            if (busy) return;
            busy = true;
            try { a(); }
            catch (Exception ex) { Log(ex); }
            finally { busy = false; }
        }

        static void Log(Exception ex)
        {
            try
            {
                string f = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "崩溃日志.log");
                string line = DateTime.Now.ToString("MM-dd HH:mm:ss") + "  管理窗 "
                    + ex.GetType().Name + ": " + ex.Message + "\r\n" + ex.StackTrace + "\r\n";
                File.AppendAllText(f, line, Encoding.UTF8);
            }
            catch { }
        }

        Button MkBtn(string text, int x, int y, int w)
        {
            Button b = new Button();
            b.Text = text; b.SetBounds(x, y, w, Dpi.Px(30));
            b.UseVisualStyleBackColor = false; b.BackColor = Skin.Chip;
            Controls.Add(b); return b;
        }

        SnippetGroup CurGroup() { return curGroup >= 0 && curGroup < book.Groups.Count ? book.Groups[curGroup] : null; }
        SnippetEntry CurEntry() { SnippetGroup g = CurGroup(); if (g == null || curEntry < 0 || curEntry >= g.Entries.Count) return null; return g.Entries[curEntry]; }

        // 把编辑框内容写回当前条目；加载过程中或无选中条目时跳过，避免空引用和重入
        void CommitEntry()
        {
            if (loading) return;
            SnippetEntry e = CurEntry();
            if (e == null) return;
            e.Title = txtTitle.Text;
            e.Body = txtBody.Text;
        }

        void ReloadGroups()
        {
            loading = true;
            lstGroups.Items.Clear();
            foreach (SnippetGroup g in book.Groups) lstGroups.Items.Add(g.Name);
            if (lstGroups.Items.Count > 0) lstGroups.SelectedIndex = curGroup >= 0 ? Math.Min(curGroup, lstGroups.Items.Count - 1) : 0;
            ReloadEntries();
        }

        void ReloadEntries()
        {
            loading = true;
            lstEntries.Items.Clear();
            SnippetGroup g = CurGroup();
            if (g == null) { loading = false; LoadEditToControls(); return; }
            foreach (SnippetEntry e in g.Entries) lstEntries.Items.Add(string.IsNullOrEmpty(e.Title) ? "（无标题）" : e.Title);
            if (lstEntries.Items.Count > 0) lstEntries.SelectedIndex = curEntry >= 0 ? Math.Min(curEntry, lstEntries.Items.Count - 1) : 0;
            LoadEditToControls();
        }

        void SelectGroup()
        {
            CommitEntry();
            CommitGroupRename();
            curGroup = lstGroups.SelectedIndex;
            curEntry = -1;
            ReloadEntries();
        }

        void SelectEntry()
        {
            CommitEntry();
            curEntry = lstEntries.SelectedIndex;
            LoadEditToControls();
        }

        void LoadEditToControls()
        {
            loading = true;
            txtGroup.Text = CurGroup() != null ? CurGroup().Name : "";
            SnippetEntry e = CurEntry();
            txtTitle.Text = e != null ? e.Title : "";
            txtBody.Text = e != null ? e.Body : "";
            txtBody.Enabled = e != null;
            txtTitle.Enabled = e != null;
            loading = false;
        }

        void CommitGroupRename()
        {
            CommitEntry();
            SnippetGroup g = CurGroup();
            if (g == null) return;
            string n = txtGroup.Text.Trim();
            if (n.Length == 0) return;
            g.Name = n;
            int i = lstGroups.SelectedIndex;
            if (i >= 0) lstGroups.Items[i] = n;
        }

        // ---------- 分类 ----------
        void GroupNew()
        {
            CommitGroupRename();
            SnippetGroup g = new SnippetGroup();
            g.Name = "新分类 " + (book.Groups.Count + 1);
            book.Groups.Add(g);
            curGroup = book.Groups.Count - 1;
            ReloadGroups();
            txtGroup.Focus();
            txtGroup.SelectAll();
        }

        void GroupDel()
        {
            SnippetGroup g = CurGroup();
            if (g == null) return;
            if (book.Groups.Count <= 1) { MessageBox.Show("至少保留一个分类。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (g.Entries.Count > 0)
            {
                if (MessageBox.Show("「" + g.Name + "」里还有 " + g.Entries.Count + " 条话术，删除分类会一并删掉。确定？",
                    "确认删除", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            }
            book.Groups.RemoveAt(curGroup);
            curGroup = Math.Min(curGroup, book.Groups.Count - 1);
            ReloadGroups();
        }

        void GroupMove(int dir)
        {
            int j = curGroup + dir;
            if (curGroup < 0 || j < 0 || j >= book.Groups.Count) return;
            SnippetGroup tmp = book.Groups[curGroup];
            book.Groups[curGroup] = book.Groups[j];
            book.Groups[j] = tmp;
            curGroup = j;
            ReloadGroups();
        }

        // ---------- 条目 ----------
        void EntryNew()
        {
            SnippetGroup g = CurGroup();
            if (g == null) { MessageBox.Show("先新建一个分类。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            SnippetEntry e = new SnippetEntry();
            e.Title = "新话术 " + (g.Entries.Count + 1);
            g.Entries.Add(e);
            curEntry = g.Entries.Count - 1;
            ReloadEntries();
            txtTitle.Focus();
            txtTitle.SelectAll();
        }

        void EntryDel()
        {
            SnippetGroup g = CurGroup();
            SnippetEntry e = CurEntry();
            if (g == null || e == null) return;
            g.Entries.RemoveAt(curEntry);
            curEntry = Math.Min(curEntry, g.Entries.Count - 1);
            ReloadEntries();
        }

        void EntryMove(int dir)
        {
            SnippetGroup g = CurGroup();
            int j = curEntry + dir;
            if (g == null || curEntry < 0 || j < 0 || j >= g.Entries.Count) return;
            SnippetEntry tmp = g.Entries[curEntry];
            g.Entries[curEntry] = g.Entries[j];
            g.Entries[j] = tmp;
            curEntry = j;
            ReloadEntries();
        }

        void SaveAndClose()
        {
            CommitGroupRename();
            try { SnippetStore.Save(SnippetStore.FilePath(), book); }
            catch (Exception ex) { MessageBox.Show("保存失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    public class ItemDialog : Form
    {
        protected override void OnShown(EventArgs e) { base.OnShown(e); Skin.Apply(this); Skin.FrontOnce(this); }

        public Item Result;

        bool appMode;
        TextBox txtName, txtIcon, txtPath, txtArgs, txtContent;
        ComboBox cmbType, cmbRunning;
        KeyBox keyBox;
        Button btnKeyFill;
        Label lblHint, lblKeyHint, lblQuickerState;
        Panel pnlApp, pnlAction;
        PictureBox picIcon;
        Button btnPickIcon, btnFromExe;
        string iconPng = "";
        bool iconManual;

        static readonly string[] ActionTypes = new string[] {
            "发送快捷键", "打开网址", "执行命令", "粘贴文字", "Quicker 动作",
            "截图取字（OCR）", "插入时间戳", "Base64 编/解码", "URL 编/解码",
            "文件哈希", "窗口置顶开关", "图片压缩", "截图转表格", "常用话术"
        };

        public ItemDialog(bool asApp, Item src)
        {
            appMode = asApp;
            Item it = src == null ? new Item() : src;

            Text = (src == null) ? (asApp ? "添加应用" : "添加动作") : "编辑按钮";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = false;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 9f);
            ClientSize = new Size(Dpi.Px(480), Dpi.Px(396));

            int x = Dpi.Px(18), w = Dpi.Px(444);

            Label l0 = new Label();
            l0.Text = "名称（显示在圆盘上）";
            l0.SetBounds(x, Dpi.Px(14), w, Dpi.Px(18));
            Controls.Add(l0);

            txtName = new TextBox();
            txtName.SetBounds(x, Dpi.Px(34), w, Dpi.Px(26));
            txtName.Text = it.Label;
            Controls.Add(txtName);

            // ---------- 应用面板 ----------
            pnlApp = new Panel();
            pnlApp.SetBounds(0, Dpi.Px(72), ClientSize.Width, Dpi.Px(168));
            pnlApp.Visible = appMode;
            Controls.Add(pnlApp);

            Label a1 = new Label();
            a1.Text = "程序路径（.exe，也支持 shell:Downloads 这种系统位置）";
            a1.SetBounds(x, Dpi.Px(2), w, Dpi.Px(18));
            pnlApp.Controls.Add(a1);

            txtPath = new TextBox();
            txtPath.SetBounds(x, Dpi.Px(22), Dpi.Px(336), Dpi.Px(26));
            txtPath.Text = it.Target;
            pnlApp.Controls.Add(txtPath);

            Button browse = new Button();
            browse.Text = "浏览…";
            browse.SetBounds(x + Dpi.Px(342), Dpi.Px(22), Dpi.Px(102), Dpi.Px(26));
            browse.Click += BrowseClick;
            pnlApp.Controls.Add(browse);

            Label a2 = new Label();
            a2.Text = "或者从正在运行的程序里挑一个";
            a2.SetBounds(x, Dpi.Px(56), w, Dpi.Px(18));
            pnlApp.Controls.Add(a2);

            cmbRunning = new ComboBox();
            cmbRunning.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbRunning.SetBounds(x, Dpi.Px(76), w, Dpi.Px(26));
            cmbRunning.Items.Add("— 从这里选一个正在运行的程序 —");
            cmbRunning.SelectedIndex = 0;
            cmbRunning.SelectedIndexChanged += RunningSelected;
            foreach (string s in RunningWindowList()) cmbRunning.Items.Add(s);
            pnlApp.Controls.Add(cmbRunning);

            Label a3 = new Label();
            a3.Text = "启动参数（可不填）";
            a3.SetBounds(x, Dpi.Px(110), w, Dpi.Px(18));
            pnlApp.Controls.Add(a3);

            txtArgs = new TextBox();
            txtArgs.SetBounds(x, Dpi.Px(130), w, Dpi.Px(26));
            txtArgs.Text = it.Args;
            pnlApp.Controls.Add(txtArgs);

            // ---------- 动作面板 ----------
            pnlAction = new Panel();
            pnlAction.SetBounds(0, Dpi.Px(72), ClientSize.Width, Dpi.Px(168));
            pnlAction.Visible = !appMode;
            Controls.Add(pnlAction);

            Label b1 = new Label();
            b1.Text = "动作类型";
            b1.SetBounds(x, Dpi.Px(2), Dpi.Px(70), Dpi.Px(18));
            pnlAction.Controls.Add(b1);

            cmbType = new ComboBox();
            cmbType.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbType.SetBounds(x, Dpi.Px(22), Dpi.Px(160), Dpi.Px(26));
            foreach (string s in ActionTypes) cmbType.Items.Add(s);
            cmbType.DropDownHeight = Dpi.Px(300);   // 动作类型多了，下拉一次尽量多显示几条
            cmbType.SelectedIndex = 0;
            cmbType.SelectedIndexChanged += TypeChanged;
            pnlAction.Controls.Add(cmbType);

            lblHint = new Label();
            lblHint.SetBounds(x + Dpi.Px(172), Dpi.Px(24), w - Dpi.Px(172), Dpi.Px(22));
            lblHint.ForeColor = Color.FromArgb(110, 116, 130);
            lblHint.Font = new Font("Microsoft YaHei UI", 8f);
            pnlAction.Controls.Add(lblHint);

            Label b2 = new Label();
            b2.Text = "内容";
            b2.SetBounds(x, Dpi.Px(58), w, Dpi.Px(18));
            pnlAction.Controls.Add(b2);

            txtContent = new TextBox();
            txtContent.SetBounds(x, Dpi.Px(78), Dpi.Px(316), Dpi.Px(26));
            pnlAction.Controls.Add(txtContent);

            Button btnTpl = new Button();
            btnTpl.Text = "常用动作…";
            btnTpl.SetBounds(x + Dpi.Px(324), Dpi.Px(78), Dpi.Px(120), Dpi.Px(26));
            btnTpl.Click += TemplateClick;
            pnlAction.Controls.Add(btnTpl);

            keyBox = new KeyBox();
            keyBox.SetBounds(x, Dpi.Px(78), Dpi.Px(232), Dpi.Px(26));
            keyBox.Visible = false;
            pnlAction.Controls.Add(keyBox);

            btnKeyFill = new Button();
            btnKeyFill.Text = "手填…";
            btnKeyFill.SetBounds(x + Dpi.Px(236), Dpi.Px(78), Dpi.Px(84), Dpi.Px(26));
            btnKeyFill.Visible = false;
            btnKeyFill.Click += FillKeyClick;
            pnlAction.Controls.Add(btnKeyFill);

            lblKeyHint = new Label();
            lblKeyHint.Text = "点这个框子，然后直接按组合键（Win 键也能录，比如 Win+V）；\r\n多个键用  |  隔开，例如  Ctrl+L | Ctrl+C";
            lblKeyHint.SetBounds(x, Dpi.Px(108), w, Dpi.Px(34));
            lblKeyHint.ForeColor = Color.FromArgb(110, 116, 130);
            lblKeyHint.Font = new Font("Microsoft YaHei UI", 8f);
            pnlAction.Controls.Add(lblKeyHint);

            lblQuickerState = new Label();
            lblQuickerState.SetBounds(x, Dpi.Px(128), w, Dpi.Px(18));
            lblQuickerState.Font = new Font("Microsoft YaHei UI", 8f);
            lblQuickerState.Visible = false;
            pnlAction.Controls.Add(lblQuickerState);

            // ---------- 图标 ----------
            Label l5 = new Label();
            l5.Text = "图标（下面这个框是预览）";
            l5.SetBounds(x, Dpi.Px(246), Dpi.Px(200), Dpi.Px(18));
            Controls.Add(l5);

            Label l5b = new Label();
            l5b.Text = "想用字符/emoji 当图标就填这里（填了就以它为准）";
            l5b.SetBounds(x + Dpi.Px(262), Dpi.Px(246), Dpi.Px(180), Dpi.Px(18));
            l5b.ForeColor = Color.FromArgb(110, 116, 130);
            l5b.Font = new Font("Microsoft YaHei UI", 8f);
            Controls.Add(l5b);

            picIcon = new PictureBox();
            picIcon.SetBounds(x, Dpi.Px(266), Dpi.Px(44), Dpi.Px(44));
            picIcon.SizeMode = PictureBoxSizeMode.Zoom;
            picIcon.BackColor = Color.FromArgb(28, 24, 48);
            picIcon.BorderStyle = BorderStyle.FixedSingle;
            Controls.Add(picIcon);

            btnPickIcon = new Button();
            btnPickIcon.Text = "选图片…";
            btnPickIcon.SetBounds(x + Dpi.Px(54), Dpi.Px(270), Dpi.Px(92), Dpi.Px(32));
            btnPickIcon.Click += PickIconClick;
            Controls.Add(btnPickIcon);

            btnFromExe = new Button();
            btnFromExe.Text = "用程序图标";
            btnFromExe.SetBounds(x + Dpi.Px(152), Dpi.Px(270), Dpi.Px(104), Dpi.Px(32));
            btnFromExe.Click += FromTargetIconClick;
            Controls.Add(btnFromExe);

            txtIcon = new TextBox();
            txtIcon.SetBounds(x + Dpi.Px(262), Dpi.Px(272), Dpi.Px(180), Dpi.Px(28));
            txtIcon.Font = new Font(Neon.IconFamily, 12f);
            txtIcon.Text = it.Icon;
            txtIcon.TextChanged += IconTextChanged;
            Controls.Add(txtIcon);

            iconPng = it.IconPng;
            iconManual = it.IconManual;
            ShowPreview();

            Button ok = new Button();
            ok.Text = "确定";
            ok.SetBounds(x + Dpi.Px(250), Dpi.Px(340), Dpi.Px(92), Dpi.Px(34));
            ok.Click += OkClick;
            Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.SetBounds(x + Dpi.Px(352), Dpi.Px(340), Dpi.Px(92), Dpi.Px(34));
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            CancelButton = cancel;

            // ---------- 初始值 ----------
            if (!appMode)
            {
                int idx = 0;
                if (it.Type == "url") idx = 1;
                else if (it.Type == "cmd") idx = 2;
                else if (it.Type == "text") idx = 3;
                else if (it.Type == "quicker") idx = 4;
                else if (it.Type == "ocr") idx = 5;
                else if (it.Type == "stamp") idx = 6;
                else if (it.Type == "b64") idx = 7;
                else if (it.Type == "urlc") idx = 8;
                else if (it.Type == "hash") idx = 9;
                else if (it.Type == "topmost") idx = 10;
                else if (it.Type == "imgzip") idx = 11;
                else if (it.Type == "ocrt") idx = 12;
                else if (it.Type == "snippets") idx = 13;
                cmbType.SelectedIndex = idx;
                if (it.Type == "keys")
                {
                    keyBox.Value = it.Target;
                    keyBox.ShowValue();
                }
                else
                {
                    txtContent.Text = it.Target;
                }
                if (keyBox.Value.Length == 0) keyBox.ShowValue();
            }
            TypeChanged(null, EventArgs.Empty);
        }

        static List<string> RunningWindowList()
        {
            List<string> list = new List<string>();
            try
            {
                Dictionary<string, bool> seen = new Dictionary<string, bool>();
                foreach (Process p in Process.GetProcesses())
                {
                    try
                    {
                        if (p.MainWindowHandle == IntPtr.Zero) continue;
                        string t = p.MainWindowTitle;
                        if (string.IsNullOrEmpty(t)) continue;
                        string line = p.ProcessName + "  ·  " + t;
                        if (line.Length > 70) line = line.Substring(0, 70);
                        if (seen.ContainsKey(line)) continue;
                        seen[line] = true;
                        list.Add(line);
                        if (list.Count >= 40) break;
                    }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
            }
            catch { }
            if (list.Count == 0) list.Add("（没找到带窗口的程序）");
            list.Sort(StringComparer.CurrentCultureIgnoreCase);
            return list;
        }

        void BrowseClick(object sender, EventArgs e)
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "选择程序";
                d.Filter = "程序 (*.exe)|*.exe|快捷方式 (*.lnk)|*.lnk|所有文件 (*.*)|*.*";
                if (d.ShowDialog(this) == DialogResult.OK)
                {
                    txtPath.Text = d.FileName;
                    if (txtName.Text.Trim().Length == 0)
                        txtName.Text = Path.GetFileNameWithoutExtension(d.FileName);
                    IconFromFile(d.FileName, true);
                }
            }
        }

        // ---------- 图标 ----------
        bool suppressIconText;

        Bitmap GlyphBmp(string ch, int px)
        {
            Bitmap b = new Bitmap(px, px);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using (Font f = new Font(Neon.IconFamily, px * 0.50f))
                using (SolidBrush br = new SolidBrush(Neon.Text))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(ch, f, br, new RectangleF(0, 0, px, px), sf);
                }
            }
            return b;
        }

        void ShowPreview()
        {
            try
            {
                if (picIcon.Image != null) { Image old = picIcon.Image; picIcon.Image = null; old.Dispose(); }
                Image img = IconStore.Get(iconPng);
                if (img != null) { picIcon.Image = new Bitmap(img); return; }
                if (txtIcon != null)
                {
                    string ch = txtIcon.Text.Trim();
                    if (ch.Length > 0) picIcon.Image = GlyphBmp(ch, Dpi.Px(40));
                }
            }
            catch { }
        }

        // 改了那个字符，就当你想改用字符图标，图片作废
        void IconTextChanged(object sender, EventArgs e)
        {
            if (suppressIconText) return;
            if (iconPng.Length > 0) iconPng = "";
            iconManual = true;      // 用户明确要这个字符，保存时别再被程序图标盖掉
            ShowPreview();
        }

        void SetIconPng(string rel)
        {
            iconPng = rel == null ? "" : rel;
            iconManual = false;
            if (iconPng.Length > 0)
            {
                suppressIconText = true;
                txtIcon.Text = "";
                suppressIconText = false;
            }
            ShowPreview();
        }

        void IconFromFile(string file, bool autoOnly)
        {
            try
            {
                Bitmap bmp = IconStore.Load(file);
                if (bmp == null)
                {
                    if (!autoOnly) MessageBox.Show("这个文件里没取出图标，换一个试试（.exe / .lnk / .ico / .png 都行）。",
                        "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                string rel = IconStore.Save(bmp, Path.GetFileNameWithoutExtension(file));
                bmp.Dispose();
                if (rel.Length == 0) return;
                SetIconPng(rel);
            }
            catch { }
        }

        void PickIconClick(object sender, EventArgs e)
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "选一个图标（程序、快捷方式、图标文件、图片都行）";
                d.Filter = "程序 / 快捷方式 / 图标|*.exe;*.lnk;*.ico|图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件 (*.*)|*.*";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                IconFromFile(d.FileName, false);
            }
        }

        void FromTargetIconClick(object sender, EventArgs e)
        {
            string path = appMode ? txtPath.Text.Trim() : "";
            if (path.Length == 0 && !appMode) path = txtContent.Text.Trim();
            string exe = IconStore.ResolveExe(path);
            if (exe == null)
            {
                MessageBox.Show("先在上面填好程序路径（或选一个正在运行的程序），再取它的图标。",
                    "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            IconFromFile(exe, false);
        }

        // 内部类型名 → 下拉框序号（必须和 ActionTypes 的顺序一致）
        static int TypeIndex(string t)
        {
            switch (t)
            {
                case "url": return 1;
                case "cmd": return 2;
                case "text": return 3;
                case "quicker": return 4;
                case "ocr": return 5;
                case "stamp": return 6;
                case "b64": return 7;
                case "urlc": return 8;
                case "hash": return 9;
                case "topmost": return 10;
                case "imgzip": return 11;
                case "ocrt": return 12;
                case "snippets": return 13;
            }
            return 0;   // keys
        }

        void TemplateClick(object sender, EventArgs e)
        {
            using (TemplateForm f = new TemplateForm())
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                cmbType.SelectedIndex = TypeIndex(f.OutType);
                if (f.OutType == "keys") { keyBox.Value = f.OutTarget; keyBox.ShowValue(); }
                else txtContent.Text = f.OutTarget;
                if (txtName.Text.Trim().Length == 0) txtName.Text = f.OutLabel;
                if (iconPng.Length == 0)
                {
                    suppressIconText = true;
                    txtIcon.Text = f.OutIcon;
                    suppressIconText = false;
                    ShowPreview();
                }
            }
        }

        // 手填快捷键：录不进去的时候（比如某些安全软件拦了键盘钩子）直接抄自己的组合键
        void FillKeyClick(object sender, EventArgs e)
        {
            string s = InputDlg.Ask(this, "手填快捷键",
                "按这个样子写：Ctrl+Alt+K   /   Win+V   /   Ctrl+L|Ctrl+C（多个键用 | 隔开）",
                keyBox.Value);
            if (s == null) return;
            keyBox.Value = s;
            keyBox.ShowValue();
        }

        // 保存时如果还没图标，就偷偷把程序自己的图标取下来，省得手动点
        void AutoIconIfEmpty()
        {
            if (iconPng.Length > 0) return;
            if (iconManual) return;     // 用户自己定的字符图标，不许覆盖
            string exe = null;
            if (appMode) exe = IconStore.ResolveExe(txtPath.Text.Trim());
            else if (CurType() == "cmd") exe = IconStore.ResolveExe(txtContent.Text.Trim());
            if (exe == null) return;
            IconFromFile(exe, true);
        }

        void RunningSelected(object sender, EventArgs e)
        {
            if (cmbRunning.SelectedIndex <= 0) return;
            string line = Convert.ToString(cmbRunning.SelectedItem);
            int sep = line.IndexOf("  ·  ");
            if (sep < 0) return;
            string procName = line.Substring(0, sep).Trim();
            string path = "";
            try
            {
                foreach (Process p in Process.GetProcessesByName(procName))
                {
                    try { if (path.Length == 0) path = p.MainModule.FileName; }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
            }
            catch { }
            if (path.Length > 0) txtPath.Text = path;
            if (txtName.Text.Trim().Length == 0) txtName.Text = procName;
            if (path.Length > 0) IconFromFile(path, true);
        }

        string CurType()
        {
            if (appMode) return "app";
            switch (cmbType.SelectedIndex)
            {
                case 1: return "url";
                case 2: return "cmd";
                case 3: return "text";
                case 4: return "quicker";
                case 5: return "ocr";
                case 6: return "stamp";
                case 7: return "b64";
                case 8: return "urlc";
                case 9: return "hash";
                case 10: return "topmost";
                case 11: return "imgzip";
                case 12: return "ocrt";
                case 13: return "snippets";
            }
            return "keys";
        }

        void TypeChanged(object sender, EventArgs e)
        {
            if (appMode) return;
            string t = CurType();

            keyBox.Visible = (t == "keys");
            btnKeyFill.Visible = (t == "keys");
            // 截图取字、截图转表格、置顶开关、常用话术不需要填任何东西
            txtContent.Visible = (t != "keys" && t != "ocr" && t != "ocrt" && t != "topmost" && t != "snippets");
            lblKeyHint.Visible = (t == "keys");
            lblQuickerState.Visible = (t == "quicker");

            if (t == "keys")
            {
                lblHint.Text = "";
            }
            else if (t == "ocr")
            {
                lblHint.Text = "点下去后在屏幕上拖一个框，框里的文字会识别出来并复制到剪贴板";
            }
            else if (t == "ocrt")
            {
                lblHint.Text = "拖一个框圈住表格，会按各列的位置对齐，列之间用制表符隔开，粘到 Excel 就是分好的列";
            }
            else if (t == "stamp")
            {
                lblHint.Text = "时间格式，例如 yyyy-MM-dd HH:mm　留空就是 年-月-日 时:分:秒";
            }
            else if (t == "b64")
            {
                lblHint.Text = "填 enc 表示把剪贴板文字编码，填 dec 表示解码";
            }
            else if (t == "urlc")
            {
                lblHint.Text = "填 enc 表示 URL 编码，填 dec 表示解码";
            }
            else if (t == "hash")
            {
                lblHint.Text = "填 md5 或 sha1 或 sha256，选文件后把哈希复制到剪贴板";
            }
            else if (t == "topmost")
            {
                lblHint.Text = "点一下把当前最前面的窗口钉在最前，再点一下取消";
            }
            else if (t == "imgzip")
            {
                lblHint.Text = "最大边长（像素），留空按 1920。会生成一张「原名_压缩.jpg」";
            }
            else if (t == "url")
            {
                lblHint.Text = "填一个网址，例如 https://creator.douyin.com";
            }
            else if (t == "cmd")
            {
                lblHint.Text = "静默跑一条命令，例如 notepad";
            }
            else if (t == "text")
            {
                lblHint.Text = "点一下就把它粘贴到当前窗口（支持中文）";
            }
            else if (t == "quicker")
            {
                lblHint.Text = "填动作ID / 动作名称，或直接粘动作库链接";
                string st = QuickerBridge.Starter();
                if (st != null)
                {
                    lblQuickerState.Text = QuickerBridge.Running()
                        ? "✔ Quicker 正在运行，动作由它执行"
                        : "✔ 已装 Quicker（没开也行，点动作时会自动帮你把它叫起来）";
                    lblQuickerState.ForeColor = Color.FromArgb(30, 130, 70);
                }
                else
                {
                    lblQuickerState.Text = "✘ 这台电脑没装 Quicker，这条动作跑不了（Quicker 动作只能由 Quicker 执行）";
                    lblQuickerState.ForeColor = Color.FromArgb(190, 80, 60);
                }
            }
            else if (t == "snippets")
            {
                lblHint.Text = "点一下弹出常用话术窗口，按分类挑一条复制粘贴；话术在「设置 → 管理常用话术」里维护";
            }
        }

        void OkClick(object sender, EventArgs e)
        {
            string name = txtName.Text.Trim();
            string type = CurType();
            string target;
            if (type == "keys") target = keyBox.Value.Trim();
            else if (appMode) target = txtPath.Text.Trim();
            else target = txtContent.Text.Trim();

            if (name.Length == 0)
            {
                MessageBox.Show("请填一个名称，圆盘上要显示它。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            // 截图取字、置顶开关、时间戳、常用话术不需要填内容
            bool noContent = (type == "ocr" || type == "ocrt" || type == "topmost" || type == "stamp" || type == "snippets");
            if (target.Length == 0 && !noContent)
            {
                MessageBox.Show(appMode ? "请选择或填写程序路径。" : "请填写动作内容。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (type == "keys")
            {
                uint m, v; string can;
                if (!Hotkey.Parse(target, out m, out v, out can))
                {
                    MessageBox.Show("这个组合键没认出来，请点框子重新按一次。", "提示",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                target = can;
            }

            if (type == "quicker")
            {
                string p;
                string id = QuickerBridge.Normalize(target, out p);
                if (id.Length == 0)
                {
                    MessageBox.Show("Quicker 动作标识是空的。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                target = id;
            }

            AutoIconIfEmpty();

            Item it = new Item();
            it.Label = name;
            it.Type = type;
            it.Target = target;
            it.Args = appMode ? txtArgs.Text.Trim() : "";
            it.Icon = txtIcon.Text.Trim();
            if (it.Icon.Length == 0) it.Icon = name.Substring(0, 1);
            it.IconPng = iconPng;
            it.IconManual = iconManual;

            Result = it;
            DialogResult = DialogResult.OK;
        }
    }

    // ========================= 添加 / 编辑一个面板 =========================
    public class ProfileDialog : Form
    {
        protected override void OnShown(EventArgs e) { base.OnShown(e); Skin.Apply(this); Skin.FrontOnce(this); }
        public string ProfileName;
        public List<string> ProcessNames;

        TextBox txtName, txtProc;
        Button btnGrab;

        public ProfileDialog(string name, List<string> procs)
        {
            Text = "面板设置";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = false;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 9f);
            ClientSize = new Size(Dpi.Px(480), Dpi.Px(250));

            int x = Dpi.Px(18), w = Dpi.Px(444);

            Label l1 = new Label();
            l1.Text = "面板名称（显示在圆盘中心）";
            l1.SetBounds(x, Dpi.Px(16), w, Dpi.Px(18));
            Controls.Add(l1);

            txtName = new TextBox();
            txtName.SetBounds(x, Dpi.Px(36), w, Dpi.Px(26));
            txtName.Text = name;
            Controls.Add(txtName);

            Label l2 = new Label();
            l2.Text = "在哪些程序里显示它（进程名，逗号分隔；留空＝通用兜底）";
            l2.SetBounds(x, Dpi.Px(74), w, Dpi.Px(18));
            Controls.Add(l2);

            txtProc = new TextBox();
            txtProc.SetBounds(x, Dpi.Px(94), Dpi.Px(310), Dpi.Px(26));
            txtProc.Text = string.Join(", ", procs.ToArray());
            Controls.Add(txtProc);

            btnGrab = new Button();
            btnGrab.Text = "抓取当前窗口";
            btnGrab.SetBounds(x + Dpi.Px(316), Dpi.Px(94), Dpi.Px(128), Dpi.Px(26));
            btnGrab.Click += GrabClick;
            Controls.Add(btnGrab);

            Label l3 = new Label();
            l3.Text = "例子：chrome, msedge    excel, et, wps    explorer（桌面）";
            l3.SetBounds(x, Dpi.Px(128), w, Dpi.Px(18));
            l3.ForeColor = Color.FromArgb(110, 116, 130);
            l3.Font = new Font("Microsoft YaHei UI", 8f);
            Controls.Add(l3);

            Label l4 = new Label();
            l4.Text = "点「抓取当前窗口」后，3 秒内切到目标软件，程序名会自动填进来。";
            l4.SetBounds(x, Dpi.Px(150), w, Dpi.Px(18));
            l4.ForeColor = Color.FromArgb(110, 116, 130);
            l4.Font = new Font("Microsoft YaHei UI", 8f);
            Controls.Add(l4);

            Button ok = new Button();
            ok.Text = "确定";
            ok.SetBounds(x + Dpi.Px(250), Dpi.Px(192), Dpi.Px(92), Dpi.Px(34));
            ok.Click += OkClick;
            Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.SetBounds(x + Dpi.Px(352), Dpi.Px(192), Dpi.Px(92), Dpi.Px(34));
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);
        }

        void GrabClick(object sender, EventArgs e)
        {
            btnGrab.Text = "3 秒后抓取…";
            btnGrab.Enabled = false;
            Hide();
            Timer t = new Timer();
            t.Interval = 3000;
            t.Tick += delegate
            {
                t.Stop();
                t.Dispose();
                string proc = Native.ProcessNameOfWindow(Native.GetForegroundWindow());
                Show();
                Activate();
                btnGrab.Text = "抓取当前窗口";
                btnGrab.Enabled = true;
                if (proc.Length > 0)
                {
                    string cur = txtProc.Text.Trim();
                    if (cur.Length == 0) cur = proc;
                    else if (cur.IndexOf(proc, StringComparison.OrdinalIgnoreCase) < 0) cur = cur + ", " + proc;
                    txtProc.Text = cur;
                }
            };
            t.Start();
        }

        void OkClick(object sender, EventArgs e)
        {
            ProfileName = txtName.Text.Trim();
            if (ProfileName.Length == 0) ProfileName = "未命名";
            ProcessNames = new List<string>();
            foreach (string s in txtProc.Text.Split(','))
            {
                string v = s.Trim();
                if (v.Length > 0 && !ProcessNames.Contains(v)) ProcessNames.Add(v);
            }
            DialogResult = DialogResult.OK;
        }
    }

    // ========================= 圆盘布局编辑器 =========================
    // 直接把图标拖到想放的格子里，位置会写进配置，以后就是固定的，不再是"随机排布"
    public class WheelView : Control
    {
        public Profile Profile;
        public event EventHandler LayoutChanged;

        Item[] map = new Item[SlotLayout.Count];
        int dragFrom = -1, hover = -1;
        int ringR, innerRingR, centerR, outerD, innerD, bandOuter, bandInner, rimGap;
        Font iconFont, numFont, labelFont;

        public WheelView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Neon.BgOuter;
            Font = new Font("Microsoft YaHei UI", 8f);
        }

        public void Reload()
        {
            map = SlotLayout.Resolve(Profile);
            Calc();
            Invalidate();
        }

        void Calc()
        {
            int R = Math.Min(Width, Height) / 2 - Dpi.Px(4);
            int pad = Dpi.Px(6);
            outerD = Dpi.Px(52);
            innerD = Dpi.Px(42);
            bandOuter = outerD / 2 + pad;
            bandInner = innerD / 2 + pad;
            rimGap = Dpi.Px(8);
            centerR = Dpi.Px(26);
            ringR = R - rimGap - bandOuter;
            innerRingR = ringR - bandOuter - Dpi.Px(11) - bandInner;

            if (iconFont != null) iconFont.Dispose();
            if (numFont != null) numFont.Dispose();
            if (labelFont != null) labelFont.Dispose();
            iconFont = new Font(Neon.IconFamily, Math.Max(9f, outerD / Dpi.S * 0.46f), FontStyle.Regular);
            numFont = new Font("Microsoft YaHei UI", 6.5f);
            labelFont = new Font("Microsoft YaHei UI", 7.5f);
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Calc(); }

        double AngleOf(int cell) { return -90.0 + cell * 45.0; }

        void CellPos(int slot, out int x, out int y)
        {
            double a = AngleOf(slot % SlotLayout.PerRing) * Math.PI / 180.0;
            int r = slot < SlotLayout.PerRing ? ringR : innerRingR;
            x = Width / 2 + (int)Math.Round(r * Math.Cos(a));
            y = Height / 2 + (int)Math.Round(r * Math.Sin(a));
        }

        // 鼠标落在哪个格位：-1 圆外，-2 中心枢纽
        int SlotAt(Point p)
        {
            double dx = p.X - Width / 2.0, dy = p.Y - Height / 2.0;
            double r = Math.Sqrt(dx * dx + dy * dy);
            if (r <= centerR + Dpi.Px(3)) return -2;
            if (r > ringR + bandOuter + rimGap + Dpi.Px(4)) return -1;
            double deg = Math.Atan2(dy, dx) * 180.0 / Math.PI;
            double norm = (deg + 90.0) % 360.0;
            if (norm < 0) norm += 360.0;
            int cell = (int)Math.Round(norm / 45.0);
            if (cell >= SlotLayout.PerRing) cell = 0;
            bool outer = Math.Abs(r - ringR) <= Math.Abs(r - innerRingR);
            return outer ? cell : cell + SlotLayout.PerRing;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(Neon.BgOuter);

            int cx = Width / 2, cy = Height / 2;
            int R = Math.Min(Width, Height) / 2 - Dpi.Px(4);

            using (SolidBrush bg = new SolidBrush(Color.FromArgb(22, 10, 38)))
                g.FillEllipse(bg, cx - R, cy - R, R * 2, R * 2);
            using (Pen edge = new Pen(Neon.Alpha(Neon.Cyan, 130), 1.8f))
                g.DrawEllipse(edge, cx - R, cy - R, R * 2, R * 2);

            // 每个边界只画一条弧：外沿 / 两圈之间共用 / 内沿
            using (Pen bp = new Pen(Neon.Alpha(Neon.Cyan, 78), 1.5f))
            {
                g.DrawEllipse(bp, cx - ringR - bandOuter, cy - ringR - bandOuter, (ringR + bandOuter) * 2, (ringR + bandOuter) * 2);
                int midR = (ringR - bandOuter + innerRingR + bandInner) / 2;
                using (Pen mp = new Pen(Neon.Alpha(Neon.Cyan, 92), 1.4f))
                    g.DrawEllipse(mp, cx - midR, cy - midR, midR * 2, midR * 2);
                g.DrawEllipse(bp, cx - innerRingR + bandInner, cy - innerRingR + bandInner, (innerRingR - bandInner) * 2, (innerRingR - bandInner) * 2);
            }

            // 8 条分隔线，画在相邻图标正中间，不穿过图标
            using (Pen sp = new Pen(Neon.Alpha(Neon.Magenta, 64), 1.1f))
            {
                for (int i = 0; i < SlotLayout.PerRing; i++)
                {
                    double a = (AngleOf(i) + 22.5) * Math.PI / 180.0;
                    int x1 = cx + (int)Math.Round(centerR * Math.Cos(a));
                    int y1 = cy + (int)Math.Round(centerR * Math.Sin(a));
                    int x2 = cx + (int)Math.Round((R - Dpi.Px(2)) * Math.Cos(a));
                    int y2 = cy + (int)Math.Round((R - Dpi.Px(2)) * Math.Sin(a));
                    g.DrawLine(sp, x1, y1, x2, y2);
                }
            }

            // 格位
            StringFormat sf = new StringFormat();
            sf.Alignment = StringAlignment.Center;
            sf.LineAlignment = StringAlignment.Center;
            sf.Trimming = StringTrimming.EllipsisCharacter;

            for (int s = 0; s < SlotLayout.Count; s++)
            {
                int x, y;
                CellPos(s, out x, out y);
                int d = s < SlotLayout.PerRing ? outerD : innerD;
                Item it = map[s];
                bool hot = (hover == s && dragFrom < 0);
                bool isDrag = (dragFrom == s);

                if (it == null)
                {
                    using (Pen dp = new Pen(Neon.Alpha(Neon.Cyan, hot ? 90 : 34), 1.2f))
                        g.DrawEllipse(dp, x - d / 2, y - d / 2, d, d);
                    using (SolidBrush tb = new SolidBrush(Neon.Alpha(Neon.Cyan, 70)))
                        g.DrawString((s + 1).ToString(), numFont, tb, x, y, sf);
                    continue;
                }

                Color accent = Neon.Accent(s);
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(30, 14, 50)))
                    g.FillEllipse(fill, x - d / 2, y - d / 2, d, d);
                using (Pen bp = new Pen(isDrag ? Neon.Text : Neon.Alpha(accent, hot ? 255 : 190), isDrag ? 2.2f : 1.4f))
                    g.DrawEllipse(bp, x - d / 2, y - d / 2, d, d);
                Image pic = string.IsNullOrEmpty(it.IconPng) ? null : IconStore.Get(it.IconPng);
                if (pic != null)
                {
                    int side = (int)(d * 0.56);
                    InterpolationMode oim = g.InterpolationMode;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(pic, new Rectangle(x - side / 2, y - side / 2 - (int)(d * 0.06), side, side));
                    g.InterpolationMode = oim;
                }
                else
                {
                    using (SolidBrush ib = new SolidBrush(Neon.Text))
                        g.DrawString(string.IsNullOrEmpty(it.Icon) ? "•" : it.Icon, iconFont, ib,
                            new RectangleF(x - d / 2, y - d / 2, d, d), sf);
                }
                using (SolidBrush nb = new SolidBrush(Neon.Alpha(accent, 210)))
                    g.DrawString((s + 1).ToString(), numFont, nb, x + d / 2 - Dpi.Px(9), y - d / 2 + Dpi.Px(2), sf);
                using (SolidBrush lb = new SolidBrush(Neon.TextDim))
                    g.DrawString(it.Label, labelFont, lb,
                        new RectangleF(x - d, y + d / 2 - Dpi.Px(2), d * 2, Dpi.Px(14)), sf);
            }

            // 中心
            using (SolidBrush hb = new SolidBrush(Color.FromArgb(40, 18, 66)))
                g.FillEllipse(hb, cx - centerR, cy - centerR, centerR * 2, centerR * 2);
            using (Pen hp = new Pen(hover == -2 ? Neon.Text : Neon.Alpha(Neon.Magenta, 170), 1.6f))
                g.DrawEllipse(hp, cx - centerR, cy - centerR, centerR * 2, centerR * 2);
            using (SolidBrush htb = new SolidBrush(Neon.Alpha(Neon.TextDim, 220)))
                g.DrawString(hover == -2 && dragFrom >= 0 ? "放手\n恢复自动" : "拖动\n图标", labelFont, htb,
                    new RectangleF(cx - centerR, cy - centerR, centerR * 2, centerR * 2), sf);

            sf.Dispose();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int s = SlotAt(e.Location);
            if (s != hover)
            {
                hover = s;
                Invalidate();
            }
            if (dragFrom >= 0) Cursor = Cursors.Hand;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hover != -1) { hover = -1; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int s = SlotAt(e.Location);
            if (s >= 0 && map[s] != null) { dragFrom = s; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragFrom < 0) return;
            int from = dragFrom;
            int to = SlotAt(e.Location);
            dragFrom = -1;

            if (to == -2)
            {
                // 拖到中心 = 这一格恢复"自动排布"
                Item it = map[from];
                if (it != null) it.Slot = -1;
                Reload();
                Fire();
                return;
            }
            if (to < 0 || to == from) { Invalidate(); return; }

            Item a = map[from];
            Item b = map[to];
            if (a == null) { Invalidate(); return; }
            map[to] = a;
            map[from] = b;
            CommitSlots();
            Reload();
            Fire();
        }

        // 把当前盘面上每个图标所在格位写死，之后位置就固定了
        void CommitSlots()
        {
            for (int s = 0; s < SlotLayout.Count; s++)
                if (map[s] != null) map[s].Slot = s;
        }

        void Fire()
        {
            if (LayoutChanged != null) LayoutChanged(this, EventArgs.Empty);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (iconFont != null) iconFont.Dispose();
                if (numFont != null) numFont.Dispose();
                if (labelFont != null) labelFont.Dispose();
                iconFont = null; numFont = null; labelFont = null;
            }
            base.Dispose(disposing);
        }
    }

    public class WheelEditorForm : Form
    {
        WheelView wheel;
        Label tip;
        Profile profile;

        public WheelEditorForm(Profile p)
        {
            profile = p;
            Text = "圆盘布局 · " + p.Name;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = false;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Neon.BgOuter;
            ClientSize = new Size(Dpi.Px(500), Dpi.Px(578));

            wheel = new WheelView();
            wheel.Profile = p;
            wheel.SetBounds(Dpi.Px(10), Dpi.Px(8), Dpi.Px(480), Dpi.Px(480));
            wheel.LayoutChanged += delegate { tip.Text = "位置已保存。把图标拖到中心圆可以让它回到自动排布。"; };
            Controls.Add(wheel);

            tip = new Label();
            tip.Text = "用鼠标把图标拖到想放的格子，两个图标会互换位置；每个圆环固定 8 格。位置关掉这个窗口就已保存。";
            tip.SetBounds(Dpi.Px(16), Dpi.Px(492), Dpi.Px(468), Dpi.Px(38));
            tip.ForeColor = Neon.TextDim;
            tip.Font = new Font("Microsoft YaHei UI", 8.5f);
            Controls.Add(tip);

            Button ok = new Button();
            ok.Text = "完成";
            ok.SetBounds(Dpi.Px(190), Dpi.Px(534), Dpi.Px(120), Dpi.Px(34));
            ok.BackColor = Color.FromArgb(40, 20, 76);
            ok.ForeColor = Neon.Cyan;
            ok.FlatStyle = FlatStyle.Flat;
            ok.FlatAppearance.BorderColor = Neon.Alpha(Neon.Cyan, 150);
            ok.Click += delegate { Close(); };
            Controls.Add(ok);
            AcceptButton = ok;

            wheel.Reload();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Skin.Apply(this);
            Skin.FrontOnce(this);
            wheel.Focus();
        }
    }

    // ========================= 设置窗口 =========================
    public class SettingsForm : Form
    {
        protected override void OnShown(EventArgs e) { base.OnShown(e); Skin.Apply(this); Skin.FrontOnce(this); }
        LauncherApp app;
        ListBox lstProfiles;
        TextBox txtName, txtProc;
        ListView lvItems;
        Button btnGrabProc;
        Button bCopy, bPaste;
        int curProfile = -1;
        bool loading;
        string snapshot = "";   // 刚打开设置窗时的配置快照，用来判断有没有没保存的改动

        // 次级设置（收进「⚙ 设置」弹层，确定后才写回 Cfg）。存值不存控件，避免弹层释放后引用失效。
        string optHotkey = null;
        bool optAuto = false;
        int optMouse = -1;
        int optLabel = -1;
        bool optLoaded;

        public SettingsForm(LauncherApp a)
        {
            app = a;
            Text = "一步 · 设置";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = false;
            Font = new Font("Microsoft YaHei UI", 9f);
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Skin.Win;
            ClientSize = new Size(Dpi.Px(920), Dpi.Px(600));
            loading = true;

            // ---------- 顶栏：标题 + 次级按钮 ----------
            Label lTitle = new Label();
            lTitle.Text = "面板与动作";
            lTitle.SetBounds(Dpi.Px(20), Dpi.Px(16), Dpi.Px(200), Dpi.Px(24));
            lTitle.Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold);
            Controls.Add(lTitle);

            Button bSnippets = MkBtn("💬 常用话术", Dpi.Px(676), Dpi.Px(14), Dpi.Px(120), Dpi.Px(32));
            bSnippets.Click += delegate { OpenSnippetManager(); };
            Button bSettings = MkBtn("⚙ 设置", Dpi.Px(804), Dpi.Px(14), Dpi.Px(96), Dpi.Px(32));
            bSettings.Click += delegate { OpenOptions(); };

            // ---------- 左：面板列表 ----------
            Label lProf = new Label();
            lProf.Text = "面板（按窗口切换）";
            lProf.SetBounds(Dpi.Px(20), Dpi.Px(36), Dpi.Px(260), Dpi.Px(16));
            lProf.ForeColor = Skin.TextSub;
            lProf.Font = new Font("Microsoft YaHei UI", 8f);
            Controls.Add(lProf);

            lstProfiles = new ListBox();
            lstProfiles.SetBounds(Dpi.Px(20), Dpi.Px(56), Dpi.Px(260), Dpi.Px(450));
            lstProfiles.IntegralHeight = false;
            lstProfiles.SelectedIndexChanged += ProfileSelected;
            Controls.Add(lstProfiles);

            Button bNew = MkBtn("新建面板", Dpi.Px(20), Dpi.Px(516), Dpi.Px(84));
            bNew.Click += delegate { NewProfile(); };
            Button bDel = MkBtn("删除", Dpi.Px(110), Dpi.Px(516), Dpi.Px(60));
            bDel.Click += delegate { DelProfile(); };
            Button bUp = MkBtn("↑", Dpi.Px(176), Dpi.Px(516), Dpi.Px(40));
            bUp.Click += delegate { MoveProfile(-1); };
            Button bDn = MkBtn("↓", Dpi.Px(220), Dpi.Px(516), Dpi.Px(40));
            bDn.Click += delegate { MoveProfile(1); };

            // ---------- 右：面板详情 ----------
            Label lName = new Label();
            lName.Text = "面板名称";
            lName.SetBounds(Dpi.Px(310), Dpi.Px(36), Dpi.Px(180), Dpi.Px(16));
            lName.ForeColor = Skin.TextSub;
            lName.Font = new Font("Microsoft YaHei UI", 8f);
            Controls.Add(lName);

            txtName = new TextBox();
            txtName.SetBounds(Dpi.Px(310), Dpi.Px(56), Dpi.Px(180), Dpi.Px(26));
            Controls.Add(txtName);

            Label lProc = new Label();
            lProc.Text = "匹配程序（逗号分隔，留空＝通用）";
            lProc.SetBounds(Dpi.Px(500), Dpi.Px(36), Dpi.Px(236), Dpi.Px(16));
            lProc.ForeColor = Skin.TextSub;
            lProc.Font = new Font("Microsoft YaHei UI", 8f);
            Controls.Add(lProc);

            txtProc = new TextBox();
            txtProc.SetBounds(Dpi.Px(500), Dpi.Px(56), Dpi.Px(236), Dpi.Px(26));
            Controls.Add(txtProc);

            btnGrabProc = MkBtn("抓取当前窗口", Dpi.Px(746), Dpi.Px(55), Dpi.Px(154), Dpi.Px(28));
            btnGrabProc.Click += delegate { GrabProcess(); };

            lvItems = new NeonListView();
            lvItems.SetBounds(Dpi.Px(310), Dpi.Px(96), Dpi.Px(590), Dpi.Px(330));
            lvItems.View = View.Details;
            lvItems.FullRowSelect = true;
            lvItems.MultiSelect = false;
            lvItems.HideSelection = false;
            lvItems.GridLines = false;
            lvItems.Columns.Add("图标", Dpi.Px(50), HorizontalAlignment.Left);
            lvItems.Columns.Add("名称", Dpi.Px(160), HorizontalAlignment.Left);
            lvItems.Columns.Add("类型", Dpi.Px(80), HorizontalAlignment.Left);
            lvItems.Columns.Add("内容", Dpi.Px(280), HorizontalAlignment.Left);
            lvItems.DoubleClick += delegate { EditItem(); };

            // 右键菜单 + Ctrl+C / Ctrl+V：在面板之间搬动作就靠这个
            ContextMenuStrip itemMenu = new ContextMenuStrip();
            itemMenu.Font = new Font("Microsoft YaHei UI", 9f);
            ToolStripMenuItem miEdit = new ToolStripMenuItem("编辑");
            miEdit.Click += delegate { EditItem(); };
            ToolStripMenuItem miCopy = new ToolStripMenuItem("复制");
            miCopy.Click += delegate { CopyItem(null, EventArgs.Empty); };
            ToolStripMenuItem miPaste = new ToolStripMenuItem("粘贴");
            miPaste.Click += delegate { PasteItem(null, EventArgs.Empty); };
            ToolStripMenuItem miDel = new ToolStripMenuItem("删除");
            miDel.Click += delegate { DelItem(); };
            itemMenu.Items.Add(miEdit);
            itemMenu.Items.Add(miCopy);
            itemMenu.Items.Add(miPaste);
            itemMenu.Items.Add(new ToolStripSeparator());
            itemMenu.Items.Add(miDel);
            lvItems.ContextMenuStrip = itemMenu;
            lvItems.KeyDown += delegate(object s, KeyEventArgs ke)
            {
                if (ke.Control && ke.KeyCode == Keys.C) { CopyItem(null, EventArgs.Empty); ke.Handled = true; }
                else if (ke.Control && ke.KeyCode == Keys.V) { PasteItem(null, EventArgs.Empty); ke.Handled = true; }
            };
            Controls.Add(lvItems);

            Button bAddApp = MkBtn("＋ 加应用", Dpi.Px(310), Dpi.Px(438), Dpi.Px(92), Dpi.Px(34));
            bAddApp.Click += delegate { AddItem(true); };

            Button bAddAct = MkBtn("＋ 加动作", Dpi.Px(408), Dpi.Px(438), Dpi.Px(92), Dpi.Px(34));
            bAddAct.Click += delegate { AddItem(false); };

            Button bEdit = MkBtn("编辑", Dpi.Px(506), Dpi.Px(438), Dpi.Px(56), Dpi.Px(34));
            bEdit.Click += delegate { EditItem(); };
            Button bDelItem = MkBtn("删除", Dpi.Px(568), Dpi.Px(438), Dpi.Px(56), Dpi.Px(34));
            bDelItem.Click += delegate { DelItem(); };
            Button bUpItem = MkBtn("↑", Dpi.Px(630), Dpi.Px(438), Dpi.Px(38), Dpi.Px(34));
            bUpItem.Click += delegate { MoveItem(-1); };
            Button bDnItem = MkBtn("↓", Dpi.Px(672), Dpi.Px(438), Dpi.Px(38), Dpi.Px(34));
            bDnItem.Click += delegate { MoveItem(1); };
            bCopy = MkBtn("复制", Dpi.Px(716), Dpi.Px(438), Dpi.Px(56), Dpi.Px(34));
            bCopy.Click += CopyItem;
            bPaste = MkBtn("粘贴", Dpi.Px(778), Dpi.Px(438), Dpi.Px(56), Dpi.Px(34));
            bPaste.Click += PasteItem;
            Button bClear = MkBtn("清空", Dpi.Px(840), Dpi.Px(438), Dpi.Px(60), Dpi.Px(34));
            bClear.Click += delegate { ClearItems(); };

            Button bLayout = MkBtn("◎ 圆盘布局", Dpi.Px(310), Dpi.Px(480), Dpi.Px(590), Dpi.Px(36));
            bLayout.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            bLayout.Click += delegate { EditLayout(); };

            // ---------- 底部 ----------
            Button bSave = MkBtn("保存并关闭", Dpi.Px(600), Dpi.Px(536), Dpi.Px(150), Dpi.Px(40));
            bSave.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            bSave.Click += delegate { SaveAll(); };

            Button bClose = MkBtn("关闭", Dpi.Px(760), Dpi.Px(536), Dpi.Px(140), Dpi.Px(40));
            bClose.Click += delegate { CloseWithCheck(); };

            LoadProfileList(0);
            loading = false;
            snapshot = ConfigStore.ToJson(app.Cfg);
        }

        Button MkBtn(string text, int x, int y, int w)
        {
            return MkBtn(text, x, y, w, Dpi.Px(30));
        }

        Button MkBtn(string text, int x, int y, int w, int h)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, y, w, h);
            b.UseVisualStyleBackColor = false;
            b.BackColor = Skin.Chip;
            Controls.Add(b);
            return b;
        }

        // ---------- 面板列表 ----------
        void FillProfileList(int keep)
        {
            lstProfiles.Items.Clear();
            foreach (Profile p in app.Cfg.Profiles)
                lstProfiles.Items.Add(p.Name + "    [" + p.RuleText() + "]");
            if (lstProfiles.Items.Count > 0)
            {
                if (keep < 0) keep = 0;
                if (keep >= lstProfiles.Items.Count) keep = lstProfiles.Items.Count - 1;
                lstProfiles.SelectedIndex = keep;
            }
        }

        void LoadProfileList(int select)
        {
            loading = true;
            FillProfileList(select);
            loading = false;
            LoadProfileDetail();
        }

        void ProfileSelected(object sender, EventArgs e)
        {
            if (loading) return;
            CommitHeader();
            LoadProfileDetail();
        }

        Profile Sel()
        {
            int i = lstProfiles.SelectedIndex;
            if (i < 0 || i >= app.Cfg.Profiles.Count) return null;
            return app.Cfg.Profiles[i];
        }

        void LoadProfileDetail()
        {
            Profile p = Sel();
            loading = true;
            if (p == null)
            {
                txtName.Text = "";
                txtProc.Text = "";
                lvItems.Items.Clear();
                curProfile = -1;
                loading = false;
                return;
            }
            txtName.Text = p.Name;
            txtProc.Text = string.Join(", ", p.Process.ToArray());
            RefreshItems();
            curProfile = lstProfiles.SelectedIndex;
            loading = false;
        }

        void RefreshItems()
        {
            lvItems.Items.Clear();
            Profile p = Sel();
            if (p == null) return;
            foreach (Item it in p.Items)
            {
                ListViewItem li = new ListViewItem(string.IsNullOrEmpty(it.IconPng) ? it.Icon : "🖼");
                li.SubItems.Add(it.Label);
                li.SubItems.Add(it.TypeName);
                li.SubItems.Add(it.ContentForList());
                li.Tag = it;
                lvItems.Items.Add(li);
            }
        }

        void CommitHeader()
        {
            if (loading) return;
            if (curProfile < 0 || curProfile >= app.Cfg.Profiles.Count) return;
            Profile p = app.Cfg.Profiles[curProfile];
            string name = txtName.Text.Trim();
            if (name.Length > 0) p.Name = name;
            p.Process.Clear();
            foreach (string s in txtProc.Text.Split(','))
            {
                string v = s.Trim();
                if (v.Length > 0 && !p.Process.Contains(v)) p.Process.Add(v);
            }
            int keep = lstProfiles.SelectedIndex;
            loading = true;
            FillProfileList(keep);
            loading = false;
        }

        void NewProfile()
        {
            CommitHeader();
            using (ProfileDialog d = new ProfileDialog("新面板", new List<string>()))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                Profile p = new Profile();
                p.Name = d.ProfileName;
                p.Process = d.ProcessNames;
                app.Cfg.Profiles.Add(p);
                LoadProfileList(app.Cfg.Profiles.Count - 1);
            }
        }

        void DelProfile()
        {
            Profile p = Sel();
            if (p == null) return;
            if (app.Cfg.Profiles.Count <= 1)
            {
                MessageBox.Show("至少要留一个面板。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show("确定删除面板「" + p.Name + "」？", "确认",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            int i = lstProfiles.SelectedIndex;
            app.Cfg.Profiles.RemoveAt(i);
            LoadProfileList(i);
        }

        void MoveProfile(int dir)
        {
            int i = lstProfiles.SelectedIndex;
            if (i < 0) return;
            int j = i + dir;
            if (j < 0 || j >= app.Cfg.Profiles.Count) return;
            Profile tmp = app.Cfg.Profiles[i];
            app.Cfg.Profiles[i] = app.Cfg.Profiles[j];
            app.Cfg.Profiles[j] = tmp;
            LoadProfileList(j);
        }

        void GrabProcess()
        {
            Profile p = Sel();
            if (p == null) return;
            btnGrabProc.Text = "3 秒后抓取…";
            btnGrabProc.Enabled = false;
            Hide();
            Timer t = new Timer();
            t.Interval = 3000;
            t.Tick += delegate
            {
                t.Stop();
                t.Dispose();
                string proc = Native.ProcessNameOfWindow(Native.GetForegroundWindow());
                Show();
                Activate();
                btnGrabProc.Text = "抓取当前窗口";
                btnGrabProc.Enabled = true;
                if (proc.Length > 0)
                {
                    string cur = txtProc.Text.Trim();
                    if (cur.Length == 0) cur = proc;
                    else if (cur.IndexOf(proc, StringComparison.OrdinalIgnoreCase) < 0) cur = cur + ", " + proc;
                    txtProc.Text = cur;
                    CommitHeader();
                }
            };
            t.Start();
        }

        // ---------- 条目 ----------
        Item SelItem()
        {
            if (lvItems.SelectedItems.Count == 0) return null;
            return lvItems.SelectedItems[0].Tag as Item;
        }

        void AddItem(bool asApp)
        {
            Profile p = Sel();
            if (p == null) return;
            CommitHeader();
            using (ItemDialog d = new ItemDialog(asApp, null))
            {
                if (d.ShowDialog(this) != DialogResult.OK || d.Result == null) return;
                p = Sel();
                if (p == null) return;
                p.Items.Add(d.Result);
                RefreshItems();
                if (lvItems.Items.Count > 0) lvItems.Items[lvItems.Items.Count - 1].Selected = true;
            }
        }

        void EditItem()
        {
            Profile p = Sel();
            Item it = SelItem();
            if (p == null || it == null) return;
            int idx = p.Items.IndexOf(it);
            using (ItemDialog d = new ItemDialog(it.IsApp, it))
            {
                if (d.ShowDialog(this) != DialogResult.OK || d.Result == null) return;
                p.Items[idx] = d.Result;
                RefreshItems();
                if (idx < lvItems.Items.Count) lvItems.Items[idx].Selected = true;
            }
        }

        void DelItem()
        {
            Profile p = Sel();
            Item it = SelItem();
            if (p == null || it == null) return;
            int idx = p.Items.IndexOf(it);
            p.Items.RemoveAt(idx);
            RefreshItems();
            if (idx < lvItems.Items.Count) lvItems.Items[idx].Selected = true;
        }

        // ---------- 复制 / 粘贴（面板之间搬按钮） ----------
        static string clipJson = "";   // 程序内部也留一份：系统剪贴板被别的程序刷掉照样能粘

        static string Str(Dictionary<string, object> d, string k)
        {
            object v;
            if (d.TryGetValue(k, out v) && v != null) return Convert.ToString(v);
            return "";
        }

        static string ItemJson(Item it)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["icon"] = it.Icon;
            d["label"] = it.Label;
            d["type"] = it.Type;
            d["target"] = it.Target;
            d["args"] = it.Args;
            d["slot"] = it.Slot;
            d["iconPng"] = it.IconPng;
            return new JavaScriptSerializer().Serialize(d);
        }

        static Item ItemFromJson(string s)
        {
            Dictionary<string, object> d = new JavaScriptSerializer().DeserializeObject(s) as Dictionary<string, object>;
            if (d == null) return null;
            Item it = new Item();
            it.Icon = Str(d, "icon");
            it.Label = Str(d, "label");
            it.Type = Str(d, "type");
            it.Target = Str(d, "target");
            it.Args = Str(d, "args");
            it.IconPng = Str(d, "iconPng");
            object slot;
            if (d.TryGetValue("slot", out slot) && slot != null)
            {
                try { it.Slot = Convert.ToInt32(slot); } catch { it.Slot = -1; }
            }
            if (it.Type.Length == 0) it.Type = "app";
            return it;
        }

        void Flash(Button b, string text)
        {
            string old = b.Text;
            b.Text = text;
            Timer t = new Timer();
            t.Interval = 1100;
            t.Tick += delegate
            {
                t.Stop();
                t.Dispose();
                try { b.Text = old; } catch { }
            };
            t.Start();
        }

        void CopyItem(object sender, EventArgs e)
        {
            Item it = SelItem();
            if (it == null)
            {
                MessageBox.Show("先在上面列表里选中一个按钮，再点「复制」。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string json = ItemJson(it);
            clipJson = json;
            try
            {
                Clipboard.SetText("YIBU1" + Convert.ToBase64String(Encoding.UTF8.GetBytes(json)));
            }
            catch { }
            if (bCopy != null) Flash(bCopy, "已复制");
        }

        void PasteItem(object sender, EventArgs e)
        {
            Profile p = Sel();
            if (p == null)
            {
                MessageBox.Show("先在左边选一个面板（比如「文件夹」），再点「粘贴」。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string json = null;
            try
            {
                if (Clipboard.ContainsText())
                {
                    string t = Clipboard.GetText().Trim();
                    if (t.StartsWith("YIBU1"))
                        json = Encoding.UTF8.GetString(Convert.FromBase64String(t.Substring(5)));
                }
            }
            catch { }
            if (json == null || json.Length == 0) json = clipJson;
            if (json == null || json.Length == 0)
            {
                MessageBox.Show("还没复制过东西。先在别的面板里选中一个按钮点「复制」，再回来点「粘贴」。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Item it = ItemFromJson(json);
            if (it == null)
            {
                MessageBox.Show("剪贴板里的内容不像是一个按钮，粘贴失败。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // 位置：目标面板那个格位已经有人了，就让它自动排，免得两个图标叠在一起
            if (it.Slot >= 0)
            {
                foreach (Item x in p.Items)
                {
                    if (x.Slot == it.Slot) { it.Slot = -1; break; }
                }
            }

            p.Items.Add(it);
            RefreshItems();
            if (lvItems.Items.Count > 0) lvItems.Items[lvItems.Items.Count - 1].Selected = true;
            if (bPaste != null) Flash(bPaste, "已粘贴");
        }

        void EditLayout()
        {
            Profile p = Sel();
            if (p == null) return;
            CommitHeader();
            using (WheelEditorForm d = new WheelEditorForm(p))
            {
                d.ShowDialog(this);
            }
            try { ConfigStore.Save(app.CfgPath, app.Cfg); } catch { }
            snapshot = ConfigStore.ToJson(app.Cfg);   // 布局已经落盘了，别再算成"没保存"
            RefreshItems();
        }

        void ClearItems()
        {
            Profile p = Sel();
            if (p == null || p.Items.Count == 0) return;
            if (MessageBox.Show("清空「" + p.Name + "」里的全部按钮？", "确认",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            p.Items.Clear();
            RefreshItems();
        }

        void MoveItem(int dir)
        {
            Profile p = Sel();
            Item it = SelItem();
            if (p == null || it == null) return;
            int i = p.Items.IndexOf(it);
            int j = i + dir;
            if (j < 0 || j >= p.Items.Count) return;
            Item tmp = p.Items[i];
            p.Items[i] = p.Items[j];
            p.Items[j] = tmp;
            RefreshItems();
            lvItems.Items[j].Selected = true;
        }

        // ---------- 保存 ----------
        // 直接点「关闭」的时候，如果还有没保存的改动，问一句再走（很多人就是这么白改的）
        void CloseWithCheck()
        {
            CommitHeader();
            bool dirty = snapshot != ConfigStore.ToJson(app.Cfg);
            if (!dirty) { Close(); return; }
            DialogResult r = MessageBox.Show("刚才的改动还没有保存。要保存了再关吗？", "还有改动没保存",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return;
            if (r == DialogResult.Yes) { SaveAll(); return; }
            Close();
        }

        void SaveAll()
        {
            CommitHeader();

            // 次级设置若用户在弹层里改过，先提交回 Cfg
            CommitOptions();

            string hk = app.Cfg.Hotkey.Trim();
            if (hk.Length == 0)
            {
                MessageBox.Show("请先在「⚙ 设置」里设置呼出快捷键。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            uint m, v; string can;
            if (!Hotkey.Parse(hk, out m, out v, out can))
            {
                MessageBox.Show("快捷键格式不对，请在「⚙ 设置」里重新按一次。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            app.Cfg.Hotkey = can;
            if (app.ApplyConfig(true)) Close();
        }

        // 把弹层里的次级项写回 Cfg（未打开过弹层时保持原值）
        void CommitOptions()
        {
            if (!optLoaded) return;
            app.Cfg.Hotkey = optHotkey;
            app.Cfg.StartWithWindows = optAuto;
            app.Cfg.MouseGesture = optMouse;
            app.Cfg.LabelMode = optLabel == 1 ? 0 : 1;
        }

        // ---------- 次级设置弹层 ----------
        void OpenOptions()
        {
            using (OptionsForm d = new OptionsForm(app.Cfg))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                // 确认后只把值拷出来，不持有弹层控件
                optHotkey = d.KeyBox.Value.Trim();
                optAuto = d.ChkAuto.Checked;
                optMouse = d.CmbMouse.SelectedIndex;
                optLabel = d.CmbLabel.SelectedIndex;
                optLoaded = true;
            }
        }

        // ---------- 常用话术管理 ----------
        void OpenSnippetManager()
        {
            using (SnippetManageForm d = new SnippetManageForm())
            {
                d.ShowDialog(this);
            }
        }
    }

    // ========================= 次级设置弹层 =========================
    public class OptionsForm : Form
    {
        protected override void OnShown(EventArgs e) { base.OnShown(e); Skin.Apply(this); Skin.FrontOnce(this); }
        public KeyBox KeyBox;
        public CheckBox ChkAuto;
        public ComboBox CmbMouse, CmbLabel;

        public OptionsForm(Config cfg)
        {
            Text = "设置";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = false;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 9f);
            ClientSize = new Size(Dpi.Px(420), Dpi.Px(320));

            int x = Dpi.Px(24), w = Dpi.Px(372);

            // 呼出快捷键
            Label l0 = new Label();
            l0.Text = "呼出快捷键";
            l0.SetBounds(x, Dpi.Px(24), w, Dpi.Px(18));
            Controls.Add(l0);
            KeyBox = new KeyBox();
            KeyBox.SetBounds(x, Dpi.Px(46), Dpi.Px(220), Dpi.Px(30));
            KeyBox.Value = cfg.Hotkey;
            KeyBox.ShowValue();
            Controls.Add(KeyBox);

            // 开机自启
            ChkAuto = new CheckBox();
            ChkAuto.Text = "开机自动启动";
            ChkAuto.SetBounds(x, Dpi.Px(96), w, Dpi.Px(24));
            ChkAuto.Checked = cfg.StartWithWindows;
            Controls.Add(ChkAuto);

            // 鼠标呼出
            Label l1 = new Label();
            l1.Text = "鼠标呼出方式";
            l1.SetBounds(x, Dpi.Px(138), w, Dpi.Px(18));
            Controls.Add(l1);
            CmbMouse = new ComboBox();
            CmbMouse.DropDownStyle = ComboBoxStyle.DropDownList;
            CmbMouse.SetBounds(x, Dpi.Px(160), Dpi.Px(260), Dpi.Px(26));
            CmbMouse.Items.Add(MouseGesture.NameOf(0));
            CmbMouse.Items.Add(MouseGesture.NameOf(1));
            CmbMouse.Items.Add(MouseGesture.NameOf(2));
            CmbMouse.SelectedIndex = cfg.MouseGesture == 1 ? 1 : (cfg.MouseGesture == 2 ? 2 : 0);
            Controls.Add(CmbMouse);

            // 名称显示
            Label l2 = new Label();
            l2.Text = "圆盘名称显示";
            l2.SetBounds(x, Dpi.Px(204), w, Dpi.Px(18));
            Controls.Add(l2);
            CmbLabel = new ComboBox();
            CmbLabel.DropDownStyle = ComboBoxStyle.DropDownList;
            CmbLabel.SetBounds(x, Dpi.Px(226), Dpi.Px(260), Dpi.Px(26));
            CmbLabel.Items.Add("选中时高亮格子");
            CmbLabel.Items.Add("一直显示名称");
            CmbLabel.SelectedIndex = cfg.LabelMode == 0 ? 1 : 0;
            Controls.Add(CmbLabel);

            Button bJson = new Button();
            bJson.Text = "直接编辑 config.json";
            bJson.FlatStyle = FlatStyle.Flat;
            bJson.Font = new Font("Microsoft YaHei UI", 8f);
            bJson.SetBounds(x, Dpi.Px(266), Dpi.Px(180), Dpi.Px(26));
            bJson.Click += delegate { LauncherApp.Current.OpenConfigFile(); };
            Controls.Add(bJson);

            Button ok = new Button();
            ok.Text = "确定";
            ok.SetBounds(x + Dpi.Px(190), Dpi.Px(278), Dpi.Px(96), Dpi.Px(32));
            ok.Click += delegate { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(ok);
            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.SetBounds(x + Dpi.Px(294), Dpi.Px(278), Dpi.Px(96), Dpi.Px(32));
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);
            CancelButton = cancel;
        }
    }

    // ========================= 主程序 =========================
    public class LauncherApp : ApplicationContext
    {
        public static LauncherApp Current;
        const int HOTKEY_ID = 0xA531;
        public const int WM_GEST_SHOW = 0x8000 + 11;   // 鼠标拖出圆盘
        public const int WM_GEST_UP = 0x8000 + 12;     // 鼠标松手，落在哪个图标就执行哪个
        public const int WM_GEST_HOVER = 0x8000 + 13;  // 鼠标移到哪个格子上（高亮）
        const string RUN_KEY = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RUN_NAME = "QuickPanel";

        public Config Cfg;
        public string CfgPath;
        public DateTime cfgStamp = DateTime.MinValue;
        public string cfgErr = null;
        public string diagText = "";

        NotifyIcon tray;
        HotkeyWindow msgWindow;
        RadialPanel panel;
        ToolStripMenuItem autoItem;
        bool hotkeyRegistered;
        SettingsForm settingsWin;
        bool settingsOpen;
        Timer hookKeep;             // 鼠标钩子保活定时器
        RadialPanel gestPanel;      // 鼠标呼出时开的那个圆盘
        bool gestActive = false;    // 鼠标呼出的圆盘是否还等着松手
        public static bool ModalOpen = false;     // 话术弹窗等模态窗是否开着
        public static SnippetForm ActiveSnippet;  // 当前开着的话术弹窗，兜底用它复位 ModalOpen

        public LauncherApp(string[] args)
        {
            Current = this;
            CfgPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
            ReloadConfig(false);

            msgWindow = new HotkeyWindow(this);
            BuildTray();
            ApplyConfig(false);

            // 鼠标钩子保活：每 10 秒看一眼，离上次安装超过 20 秒就重装一次。
            // 低级钩子被系统"静默移除"时程序收不到任何通知，只能靠这个定期兜底，让右键手势最多失效十几秒就自愈。
            hookKeep = new Timer();
            hookKeep.Interval = 10000;
            hookKeep.Tick += delegate { MouseGesture.KeepAlive(); };
            hookKeep.Start();

            if (args != null && args.Length > 0)
            {
                string a = args[0].ToLowerInvariant();
                if (a == "--show" || a == "/show" || a == "-s")
                {
                    Timer t = new Timer();
                    t.Interval = 300;
                    t.Tick += delegate { t.Stop(); t.Dispose(); OpenPanel(); };
                    t.Start();
                }
                else if (a == "--settings" || a == "/settings" || a == "-t")
                {
                    Timer t2 = new Timer();
                    t2.Interval = 300;
                    t2.Tick += delegate { t2.Stop(); t2.Dispose(); ShowSettings(); };
                    t2.Start();
                }
            }
        }

        public void ReloadConfig(bool notifyUser)
        {
            string err;
            Cfg = ConfigStore.Load(CfgPath, out err);
            try { if (File.Exists(CfgPath)) cfgStamp = File.GetLastWriteTimeUtc(CfgPath); } catch { }
            if (!File.Exists(CfgPath))
            {
                try { ConfigStore.Save(CfgPath, Cfg); } catch { }
            }
            if (err != null) Notify("配置文件有问题，已用内置示例启动：\r\n" + err, ToolTipIcon.Warning);
            else if (notifyUser) Notify("配置已重新加载。");
            UiPrefs.LabelMode = Cfg.LabelMode;
            FillMissingIcons();
            if (tray != null) UpdateAutoItem();
        }

        // 老配置里的应用还没有真图标（只有 emoji），启动时补一批，省得一个个手点
        void FillMissingIcons()
        {
            bool changed = false;
            try
            {
                foreach (Profile p in Cfg.Profiles)
                {
                    foreach (Item it in p.Items)
                    {
                        if (!string.IsNullOrEmpty(it.IconPng)) continue;
                        if (it.IconManual) continue;       // 用户自己定的图标，别动
                        if (it.Type != "app" && it.Type != "cmd") continue;
                        string exe = IconStore.ResolveExe(it.Target);
                        if (exe == null) continue;
                        Bitmap bmp = IconStore.Load(exe);
                        if (bmp == null) continue;
                        string rel = IconStore.Save(bmp, Path.GetFileNameWithoutExtension(exe));
                        bmp.Dispose();
                        if (rel.Length == 0) continue;
                        it.IconPng = rel;
                        changed = true;
                    }
                }
            }
            catch { }
            if (changed)
            {
                try { ConfigStore.Save(CfgPath, Cfg); } catch { }
            }
        }

        public bool ApplyConfig(bool save)
        {
            if (save)
            {
                try { ConfigStore.Save(CfgPath, Cfg); }
                catch (Exception ex)
                {
                    Notify("保存配置失败：" + ex.Message, ToolTipIcon.Error);
                    return false;
                }
            }

            uint mods, vk;
            string canonical;
            if (!Hotkey.Parse(Cfg.Hotkey, out mods, out vk, out canonical))
            {
                Notify("快捷键写法无法识别：" + Cfg.Hotkey + "，暂用 Ctrl+Alt+Space", ToolTipIcon.Warning);
                mods = Native.MOD_CONTROL | Native.MOD_ALT;
                vk = 0x20;
                canonical = "Ctrl+Alt+Space";
            }
            Cfg.Hotkey = canonical;

            if (hotkeyRegistered)
            {
                Native.UnregisterHotKey(msgWindow.Handle, HOTKEY_ID);
                hotkeyRegistered = false;
            }
            hotkeyRegistered = Native.RegisterHotKey(msgWindow.Handle, HOTKEY_ID, mods | Native.MOD_NOREPEAT, vk);

            MouseGesture.Apply(Cfg.MouseGesture, msgWindow.Handle);   // 鼠标呼出（右键/中键拖动）

            SetAutoStart(Cfg.StartWithWindows);
            UpdateAutoItem();

            if (!hotkeyRegistered)
            {
                Notify("快捷键 " + canonical + " 被别的程序占用了，请换一个。", ToolTipIcon.Warning);
                return false;
            }
            return true;
        }

        void BuildTray()
        {
            tray = new NotifyIcon();
            tray.Icon = AppIcon(16);
            tray.Text = "一步";
            tray.Visible = true;
            // 左键单击托盘图标 = 直接开设置（右键仍然是菜单）
            tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ShowSettings();
            };

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Font = new Font("Microsoft YaHei UI", 9f);

            ToolStripMenuItem settings = new ToolStripMenuItem("设置…（单击托盘图标也是这里）");
            settings.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            settings.Click += delegate { ShowSettings(); };
            menu.Items.Add(settings);

            ToolStripMenuItem open = new ToolStripMenuItem("现在呼出面板");
            open.Click += delegate { OpenPanel(); };
            menu.Items.Add(open);

            autoItem = new ToolStripMenuItem("开机自动启动");
            autoItem.Click += delegate
            {
                Cfg.StartWithWindows = !Cfg.StartWithWindows;
                ApplyConfig(true);
            };
            menu.Items.Add(autoItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem check = new ToolStripMenuItem("当前窗口是哪个程序（配置用）");
            check.Click += delegate
            {
                IntPtr h = Native.GetForegroundWindow();
                Native.POINT pt;
                Native.GetCursorPos(out pt);
                IntPtr under = Native.WindowFromPoint(pt);
                IntPtr root = under != IntPtr.Zero ? Native.GetAncestor(under, Native.GA_ROOT) : IntPtr.Zero;
                string proc, title, diag;
                Profile p = PickProfile(Cfg, h, out proc, out title, out diag);
                Notify("前台进程：" + Native.ProcessNameOfWindow(h)
                    + "\r\n鼠标下进程：" + Native.ProcessNameOfWindow(root)
                    + "（" + Native.ProcessNameOfWindow(under) + "）"
                    + "\r\n判定依据：" + diag
                    + "\r\n命中的面板：" + (p != null ? p.Name : "（无）")
                    + "\r\n按钮数：" + (p != null ? p.Items.Count.ToString() : "0"), ToolTipIcon.Info);
            };
            menu.Items.Add(check);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem quit = new ToolStripMenuItem("退出");
            quit.Click += delegate { Quit(); };
            menu.Items.Add(quit);

            tray.ContextMenuStrip = menu;
            UpdateAutoItem();
        }

        // 各窗口共用的标题栏图标（取一次就缓存着，别每个窗都去 extract 一遍）
        static Icon appIcon32;
        public static Icon AppIcon32
        {
            get
            {
                if (appIcon32 == null) appIcon32 = AppIcon(32);
                return appIcon32;
            }
        }

        // 程序自己的图标：优先读同目录的「一步.ico」（里面带 16~256 多种尺寸，能按需取到最清楚的那张），
        // 没有就退回 exe 里打进去的那张，再不行才是系统默认图标
        public static Icon AppIcon(int size)
        {
            try
            {
                string dir = Path.GetDirectoryName(Application.ExecutablePath);
                string ico = Path.Combine(dir, "一步.ico");
                if (File.Exists(ico)) return new Icon(ico, size, size);
            }
            catch { }
            try
            {
                Icon i = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (i != null) return i;
            }
            catch { }
            return SystemIcons.Application;
        }

        void UpdateAutoItem()
        {
            if (autoItem != null) autoItem.Checked = Cfg.StartWithWindows;
            if (tray != null) tray.Text = "一步（" + Cfg.Hotkey + "）";
        }

        public void ShowSettings()
        {
            // 双击托盘会连发两次左键：已经在开着就把它拉到前面，别开第二个
            if (settingsOpen && settingsWin != null)
            {
                try
                {
                    if (settingsWin.WindowState == FormWindowState.Minimized) settingsWin.WindowState = FormWindowState.Normal;
                    settingsWin.Activate();
                }
                catch { }
                return;
            }

            if (panel != null && panel.Visible) panel.HidePanel();
            settingsOpen = true;
            try
            {
                settingsWin = new SettingsForm(this);
                settingsWin.ShowDialog();
            }
            finally
            {
                settingsOpen = false;
                settingsWin = null;
                // 设置窗是内存大户：里面几十个列表项、每个都带一张图标位图、还有 ImageList。
                // 关掉之后过一会儿把这些垃圾收干净，并把用不上的内存还给系统。
                RadialPanel.TrimIdle();
            }
        }

        public void OpenConfigFile()
        {
            try
            {
                if (!File.Exists(CfgPath)) ConfigStore.Save(CfgPath, Cfg);
                Process.Start("notepad.exe", "\"" + CfgPath + "\"");
            }
            catch (Exception ex) { Notify("打不开配置文件：" + ex.Message, ToolTipIcon.Error); }
        }

        // 呼出记录：出问题时看这个文件就知道当时认成了哪个程序、选了哪个面板、面板有没有真的显示出来
        public void Log(string s)
        {
            try
            {
                string f = Path.Combine(Path.GetDirectoryName(CfgPath), "呼出记录.log");
                if (File.Exists(f) && new FileInfo(f).Length > 65536) File.Delete(f);
                File.AppendAllText(f, DateTime.Now.ToString("MM-dd HH:mm:ss") + "  " + s + "\r\n", Encoding.UTF8);
            }
            catch { }
        }

        public void OpenPanel()
        {
            OpenPanelCore(false, Point.Empty);
        }

        // 鼠标呼出时，钩子用它来算"现在光标压在哪个格子上"
        public static int SlotAtCursorForGesture()
        {
            LauncherApp a = LauncherApp.Current;
            if (a == null) return -1;
            RadialPanel gp = a.gestPanel;
            if (gp == null || !gp.Visible) return -1;
            Native.POINT pt;
            if (!Native.GetCursorPos(out pt)) return -1;
            return gp.SlotAtScreen(new Point(pt.X, pt.Y));
        }

        public void OnGestureHover(int slot)
        {
            RadialPanel gp = gestPanel;
            if (gp == null || !gp.Visible) return;
            gp.SetHoverSlot(slot);
            gp.SetGuide(MouseGesture.LastPoint);
        }

        // 鼠标拖出来了：圆盘摆在按下的那一点上，等着松手
        public void OnGestureShow()
        {
            if (gestActive) return;
            gestActive = true;
            OpenPanelCore(true, MouseGesture.StartPoint);
            Log("手势呼出 面板=" + (gestPanel != null && gestPanel.Visible));
        }

        // 松手了：鼠标落在哪个图标上就执行哪个；落在空白处就收起来
        public void OnGestureUp()
        {
            if (!gestActive) return;
            gestActive = false;
            RadialPanel gp = gestPanel;
            gestPanel = null;
            if (gp == null) return;
            gp.GestureDone = true;

            Native.POINT pt;
            Native.GetCursorPos(out pt);
            Point at = new Point(pt.X, pt.Y);

            // 圆盘已经不再接鼠标消息，松开事件在钩子里就被吞掉了，可以直接执行
            try { gp.RunAtScreen(at); } catch { try { gp.HidePanel(); } catch { } }
        }

        // 小延时（跑在 UI 线程上），用来错开"松手消息"和"执行动作"的先后
        void Delay(int ms, Action a)
        {
            Timer t = new Timer();
            t.Interval = ms;
            t.Tick += delegate { t.Stop(); t.Dispose(); try { a(); } catch { } };
            t.Start();
        }

        void OpenPanelCore(bool byGesture, Point at)
        {
            // 设置窗或话术/管理等模态弹窗开着时，不再叠加新圆盘，避免多层窗口堆叠造成卡顿
            if (settingsOpen) { if (byGesture) gestActive = false; return; }
            if (LauncherApp.ModalOpen)
            {
                // 兜底：话术窗若已不可见（被关/异常/失焦自动关），复位 ModalOpen，别让圆盘永久呼不出来
                SnippetForm sf = LauncherApp.ActiveSnippet;
                if (sf == null || !sf.Visible) { LauncherApp.ActiveSnippet = null; LauncherApp.ModalOpen = false; }
                else { if (byGesture) gestActive = false; return; }
            }
            if (panel != null && panel.Visible) { panel.HidePanel(); if (byGesture) { gestActive = false; } return; }

            // 设置窗没开着就顺手把磁盘上的配置读一遍：免得内存里留着旧数据，呼出却对不上
            if (settingsWin == null || !settingsWin.Visible)
            {
                try
                {
                    if (File.Exists(CfgPath))
                    {
                        DateTime t = File.GetLastWriteTimeUtc(CfgPath);
                        if (t != cfgStamp)
                        {
                            string e2;
                            Config nc = ConfigStore.Load(CfgPath, out e2);
                            if (e2 == null)
                            {
                                Cfg = nc;   // 读坏了就留着内存里这份，别把好的顶掉
                                UiPrefs.LabelMode = Cfg.LabelMode;
                            }
                            cfgStamp = t;
                        }
                    }
                }
                catch { }
            }

            IntPtr fg = Native.GetForegroundWindow();
            string proc;
            string title;
            string diag;
            Profile p = PickProfile(Cfg, fg, out proc, out title, out diag);
            diagText = diag;
            if (p == null || p.Items.Count == 0)
            {
                if (!byGesture)
                    Notify((proc.Length > 0 ? proc : "这个窗口") + " 还没有按钮", ToolTipIcon.Info);
                return;
            }

            if (panel != null) { try { panel.Dispose(); } catch { } }
            try
            {
                // 鼠标手势呼出的圆盘不抢前台（第二个参数传 byGesture = true 表示 noActivate），
                // 原窗口一直是前台，松手执行动作不用来回切窗口，也就不会卡那么一下。
                panel = new RadialPanel(p, fg, delegate(string m) { Notify(m, ToolTipIcon.Error); }, byGesture);
                if (byGesture)
                {
                    panel.GestureButton = MouseGesture.Mode;
                    panel.FromGesture = true;
                    gestPanel = panel;
                    panel.ShowAt(at);
                }
                else
                {
                    panel.ShowAtCursor();
                }
                Native.POINT lp; Native.GetCursorPos(out lp);
                IntPtr lu = Native.WindowFromPoint(lp);
                IntPtr lr = lu != IntPtr.Zero ? Native.GetAncestor(lu, Native.GA_ROOT) : IntPtr.Zero;
                if (lr == IntPtr.Zero) lr = lu;
                Log("呼出 前台=" + Native.ProcessNameOfWindow(fg) + "(" + Native.ClassOfWindow(fg) + ")"
                    + " 鼠标下=" + Native.ProcessNameOfWindow(lr) + "(" + Native.ClassOfWindow(lr) + ")"
                    + " 判定=" + diag + " 面板=" + p.Name + " 按钮=" + p.Items.Count
                    + " 可见=" + panel.Visible + " 位置=" + panel.Bounds);
                RadialPanel opened = panel;
                Timer chk = new Timer();
                chk.Interval = 1200;
                chk.Tick += delegate
                {
                    chk.Stop(); chk.Dispose();
                    try { Log("1.2秒后 仍可见=" + opened.Visible); } catch { }
                };
                chk.Start();
            }
            catch (Exception ex)
            {
                Log("呼出异常 " + ex.Message);
                if (byGesture) gestActive = false;
                else Notify("呼出圆盘出错：" + ex.Message, ToolTipIcon.Error);
            }
        }

        // 面板归属判断，规则固定，以后新装任何程序都不用再改这里：
        //   最优先：鼠标正指着任务栏（含托盘）→ 通用。前台开着浏览器也一样，
        //           鼠标落在任务栏就是想用通用面板，这个意图压过前台程序。
        //   第 1 步：前台程序有专属面板 → 用它的（浏览器、Excel 走这条）；
        //   第 2 步：前台没有专属面板（桌面、微信、SpeedBall 这种常驻悬浮球/手势工具、没前台）
        //           → 一律按鼠标位置判：桌面 → 桌面面板；别的程序有面板 → 它的面板；否则通用；
        //   第 3 步：连鼠标都取不到 → 通用。
        public static Profile PickProfile(Config cfg, IntPtr fg, out string usedProc, out string usedTitle, out string diag)
        {
            usedProc = "";
            usedTitle = "";
            diag = "";
            string self = "";
            try { self = Process.GetCurrentProcess().ProcessName; } catch { }

            string fgProc = Native.ProcessNameOfWindow(fg);
            string fgTitle = Native.WindowTitle(fg);
            bool fgIsSelf = fgProc.Length > 0 && self.Length > 0 && string.Equals(fgProc, self, StringComparison.OrdinalIgnoreCase);
            bool fgIsDesk = Native.IsDesktopWindow(fg);
            bool fgIsBar = Native.IsTaskbarWindow(fg);

            // 最优先：鼠标正指着任务栏（含托盘）→ 通用。
            // 前台是浏览器也一样——鼠标落在任务栏，说明这次就是想用通用面板。
            Native.POINT pt0;
            bool hasPt = Native.GetCursorPos(out pt0);
            if (hasPt)
            {
                IntPtr u0 = Native.WindowFromPoint(pt0);
                IntPtr r0 = u0 != IntPtr.Zero ? Native.GetAncestor(u0, Native.GA_ROOT) : IntPtr.Zero;
                if (Native.IsTaskbarWindow(u0) || Native.IsTaskbarWindow(r0))
                {
                    diag = "鼠标在任务栏";
                    usedProc = "explorer";
                    return cfg.Match("", "");
                }
            }

            // 第 1 步：前台程序的专属面板（explorer 不算：桌面/文件夹/任务栏都是它，得单独判）
            if (!fgIsSelf && !fgIsDesk && !fgIsBar && fgProc.Length > 0)
            {
                Profile hit = cfg.MatchStrict(GuardExplorer(fgProc), fgTitle);
                if (hit != null) { usedProc = fgProc; usedTitle = fgTitle; diag = "前台 " + fgProc; return hit; }
            }

            // 第 2 步：前台没有专属面板（桌面、微信、悬浮球/手势工具、或者干脆没前台）
            // → 一律按"鼠标指着哪儿"来判。这一条是关键：SpeedBall 这类常驻工具会一直占着前台，
            //   如果这时只看前台就永远出通用面板，所以必须回落到鼠标。
            if (hasPt)
            {
                Native.POINT pt0b;
                Native.GetCursorPos(out pt0b);
                IntPtr under = Native.WindowFromPoint(pt0b);
                IntPtr root = under != IntPtr.Zero ? Native.GetAncestor(under, Native.GA_ROOT) : IntPtr.Zero;
                if (root == IntPtr.Zero) root = under;

                bool overDesk = Native.IsDesktopWindow(under) || Native.IsDesktopWindow(root);
                string underProc = Native.ProcessNameOfWindow(root);

                if (overDesk) { diag = "鼠标在桌面"; usedProc = "explorer"; return DesktopOrDefault(cfg); }
                // 鼠标停在本程序自己的窗口上（比如上一次的圆盘还没收）→ 通用
                if (underProc.Length == 0 || (self.Length > 0 && string.Equals(underProc, self, StringComparison.OrdinalIgnoreCase)))
                { diag = "鼠标在圆盘自己身上"; return cfg.Match("", ""); }
                // 鼠标下的程序有专属面板 → 用它（文件夹窗口是 explorer，被挡掉）
                Profile h2 = cfg.MatchStrict(GuardExplorer(underProc), Native.WindowTitle(root));
                if (h2 != null) { usedProc = underProc; diag = "鼠标下 " + underProc; return h2; }
                // 前台是桌面、鼠标指着 explorer 的其他窗口（桌面右键菜单之类）→ 仍算桌面
                if (fgIsDesk && string.Equals(underProc, "explorer", StringComparison.OrdinalIgnoreCase))
                { diag = "桌面上的菜单"; return DesktopOrDefault(cfg); }
                diag = "鼠标下无专属 " + underProc;
                return cfg.Match("", "");
            }

            // 第 3 步：连鼠标位置都取不到 → 通用
            usedProc = fgProc;
            usedTitle = fgTitle;
            diag = fgProc.Length > 0 ? "无专属面板 " + fgProc : "没有前台窗口";
            return cfg.Match("", "");
        }

        // explorer 是桌面、任务栏、文件夹窗口共用的进程名，不能凭它直接命中"桌面"面板
        static string GuardExplorer(string proc)
        {
            if (string.Equals(proc, "explorer", StringComparison.OrdinalIgnoreCase)) return "";
            return proc;
        }

        // 只有真正的桌面才用「桌面」面板；没配就退通用
        static Profile DesktopOrDefault(Config cfg)
        {
            Profile d = cfg.MatchStrict("explorer", "");
            if (d != null) return d;
            return cfg.Match("", "");
        }

        public void OnHotkey()
        {
            OpenPanel();
        }

        void Notify(string msg)
        {
            Notify(msg, ToolTipIcon.None);
        }

        void Notify(string msg, ToolTipIcon icon)
        {
            try { if (tray != null) tray.ShowBalloonTip(4000, "一步", msg, icon); }
            catch { }
            if (icon == ToolTipIcon.Error)
            {
                try { MessageBox.Show(msg, "一步", MessageBoxButtons.OK, MessageBoxIcon.Warning); } catch { }
            }
        }

        void SetAutoStart(bool on)
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RUN_KEY, true))
                {
                    if (k == null) return;
                    if (on) k.SetValue(RUN_NAME, "\"" + Application.ExecutablePath + "\"");
                    else if (k.GetValue(RUN_NAME) != null) k.DeleteValue(RUN_NAME, false);
                }
            }
            catch { }
        }

        void Quit()
        {
            try { Native.UnregisterHotKey(msgWindow.Handle, HOTKEY_ID); } catch { }
            if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
            msgWindow.DestroyHandle();
            ExitThread();
        }
    }

    // ========================= 鼠标呼出（按住右键/中键拖动） =========================
    // 只在"按住不放 + 拖出十几像素"时才出圆盘，单纯右键点一下（弹右键菜单）不受影响。
    // 钩子里绝不开窗口（会把整台机器的鼠标卡住），只往主窗口丢一条消息，由界面线程去做。
    public static class MouseGesture
    {
        public const int None = 0, Right = 1, Middle = 2;

        public static int Mode = None;
        public static bool Armed = false;      // 触发键已按下，还没松
        public static bool Posted = false;     // 已经通知界面线程开出圆盘了
        public static Point StartPoint = Point.Empty;   // 按下的那一点（圆盘就摆在这儿）
        public static Point LastPoint = Point.Empty;    // 最近一次鼠标位置（引导线终点）
        public static IntPtr DownWindow = IntPtr.Zero;  // 按下时鼠标底下的那个窗口
        public static int LastSlot = -2;                // 上一次通知的高亮格位
        public static IntPtr Sink = IntPtr.Zero;

        static IntPtr hook = IntPtr.Zero;
        static Native.LowLevelMouseProc proc;   // 静态字段持有，防止被 GC 回收后钩子失效

        public static bool Installed { get { return hook != IntPtr.Zero; } }

        static int Threshold { get { return Dpi.Px(14); } }

        // 自己补发的点击带这个记号：钩子看到它就知道是自己发的，直接放行。
        const long TAG = 0x59494255;
        static int downAt = 0;   // 触发键按下的时刻（超时保护用）

        static void Log(string s)
        {
            try
            {
                string f = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "呼出记录.log");
                if (File.Exists(f) && new FileInfo(f).Length > 65536) File.Delete(f);
                File.AppendAllText(f, DateTime.Now.ToString("MM-dd HH:mm:ss") + "  " + s + "\r\n", Encoding.UTF8);
            }
            catch { }
        }

        public static string NameOf(int m)
        {
            if (m == Right) return "按住右键拖动";
            if (m == Middle) return "按住中键拖动";
            return "关闭（只用快捷键）";
        }

        public static void Apply(int mode, IntPtr sink)
        {
            Sink = sink;
            Mode = mode;
            Armed = false;
            Posted = false;
            if (mode == None) { Uninstall(); return; }
            if (hook != IntPtr.Zero) return;
            installedAt = Environment.TickCount;
            try
            {
                proc = new Native.LowLevelMouseProc(HookProc);
                hook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, proc, Native.GetModuleHandle(null), 0);
                Log("鼠标钩子已安装 mode=" + mode + " handle=" + hook);
            }
            catch { hook = IntPtr.Zero; }
        }

        public static void Uninstall()
        {
            Mode = None;
            Armed = false;
            Posted = false;
            if (hook != IntPtr.Zero)
            {
                try { Native.UnhookWindowsHookEx(hook); } catch { }
                hook = IntPtr.Zero;
            }
        }

        static int installedAt;   // 上次装钩子的时刻

        // 【自愈】Windows 有个规则：低级钩子的回调若响应超时（约 300 毫秒，比如界面线程正在做内存回收、
        // 代码页面被换出磁盘），系统会把钩子"静默移除"——程序完全不知情，右键手势从此永远失效，只能重启。
        // 系统不提供"钩子还在不在"的查询，所以只能定期重装一次（开销微乎其微），并在空闲回收之后立刻补装。
        public static void Reinstall()
        {
            if (Mode == None) return;
            if (Armed) return;   // 手势正按着，别在半路动钩子
            IntPtr old = hook;
            hook = IntPtr.Zero;
            if (old != IntPtr.Zero) { try { Native.UnhookWindowsHookEx(old); } catch { } }
            try
            {
                if (proc == null) proc = new Native.LowLevelMouseProc(HookProc);
                hook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, proc, Native.GetModuleHandle(null), 0);
                installedAt = Environment.TickCount;
            }
            catch { hook = IntPtr.Zero; }
        }

        // 每 10 秒被叫一次：离上次安装超过 20 秒就重装，顺手兜住被系统悄悄卸掉的情况
        public static void KeepAlive()
        {
            if (Mode == None) return;
            if (unchecked(Environment.TickCount - installedAt) < 20000) return;
            Reinstall();
        }

        // ===================== 钩子回调：所有逻辑都在这一个函数里 =====================
        static IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam)
        {
            // 钩子回调里有任何异常都必须放行，否则整台电脑的鼠标会瞬间卡死
            try
            {
                if (code < 0 || Mode == None) return Native.CallNextHookEx(hook, code, wParam, lParam);

                int msg = wParam.ToInt32();
                int downMsg = Mode == Right ? Native.WM_RBUTTONDOWN : Native.WM_MBUTTONDOWN;
                int upMsg = Mode == Right ? Native.WM_RBUTTONUP : Native.WM_MBUTTONUP;
                if (msg != downMsg && msg != Native.WM_MOUSEMOVE && msg != upMsg)
                    return Native.CallNextHookEx(hook, code, wParam, lParam);

                Native.MSLLHOOKSTRUCT ms = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));

                // 【放行】自己补发的点击（带记号），以及其他程序注入的事件
                if (ms.dwExtraInfo == new IntPtr(TAG)) return Native.CallNextHookEx(hook, code, wParam, lParam);
                if ((ms.flags & Native.LLMHF_INJECTED) != 0) return Native.CallNextHookEx(hook, code, wParam, lParam);

                // ---------- 按下 ----------
                if (msg == downMsg)
                {
                    Armed = true;
                    Posted = false;
                    LastSlot = -2;
                    StartPoint = new Point(ms.pt.X, ms.pt.Y);
                    LastPoint = StartPoint;
                    downAt = Environment.TickCount;
                    return (IntPtr)1;   // 吞掉按下：底下的程序不知道右键被动过
                }

                // ---------- 移动 ----------
                if (msg == Native.WM_MOUSEMOVE)
                {
                    if (Armed && !Posted)
                    {
                        int dx = ms.pt.X - StartPoint.X;
                        int dy = ms.pt.Y - StartPoint.Y;
                        int th = Threshold;
                        if (dx * dx + dy * dy >= th * th)
                        {
                            Posted = true;
                            Native.PostMessage(Sink, LauncherApp.WM_GEST_SHOW, IntPtr.Zero, IntPtr.Zero);
                        }
                        // 【保险】按住超过 1.5 秒还没拖出圆盘：放弃拦截，把这次当成普通长按
                        else if (unchecked(Environment.TickCount - downAt) > 1500)
                        {
                            Armed = false;
                        }
                    }
                    else if (Posted)
                    {
                        Point now = new Point(ms.pt.X, ms.pt.Y);
                        int s = -1;
                        try { s = LauncherApp.SlotAtCursorForGesture(); } catch { }
                        bool moved = Math.Abs(now.X - LastPoint.X) + Math.Abs(now.Y - LastPoint.Y) >= 5;
                        if (s != LastSlot || moved)
                        {
                            LastSlot = s;
                            LastPoint = now;
                            Native.PostMessage(Sink, LauncherApp.WM_GEST_HOVER, (IntPtr)s, IntPtr.Zero);
                        }
                    }
                    // 移动事件永远放行，绝不吞
                    return Native.CallNextHookEx(hook, code, wParam, lParam);
                }

                // ---------- 松开 ----------
                if (!Armed)
                {
                    // 已经放弃拦截了，这次松开原样放行
                    return Native.CallNextHookEx(hook, code, wParam, lParam);
                }
                Armed = false;

                if (Posted)
                {
                    // 手势完成：圆盘按光标所在格子执行，松开事件吞掉（底下程序没收到过 down，也不能收到 up）
                    Posted = false;
                    LastSlot = -2;
                    Native.PostMessage(Sink, LauncherApp.WM_GEST_UP, IntPtr.Zero, IntPtr.Zero);
                    return (IntPtr)1;
                }

                // 没拖动（原地点了一下）：把这一下完整地还给系统，右键菜单照常弹出
                int mode = Mode;
                System.Threading.ThreadPool.QueueUserWorkItem(delegate(object o)
                {
                    try { System.Threading.Thread.Sleep(25); Native.SendInputClick(mode); }
                    catch { }
                });
                return (IntPtr)1;
            }
            catch
            {
                return Native.CallNextHookEx(hook, code, wParam, lParam);
            }
        }
    }


    // ========================= 收全局热键的隐藏窗口 =========================
    public class HotkeyWindow : NativeWindow
    {
        LauncherApp app;

        public HotkeyWindow(LauncherApp a)
        {
            app = a;
            CreateParams cp = new CreateParams();
            cp.Caption = "QuickPanelHotkeySink";
            CreateHandle(cp);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY)
            {
                app.OnHotkey();
                return;
            }
            if (m.Msg == LauncherApp.WM_GEST_SHOW)
            {
                app.OnGestureShow();
                return;
            }
            if (m.Msg == LauncherApp.WM_GEST_UP)
            {
                app.OnGestureUp();
                return;
            }
            if (m.Msg == LauncherApp.WM_GEST_HOVER)
            {
                app.OnGestureHover((int)m.WParam);
                return;
            }
            base.WndProc(ref m);
        }
    }

    // ========================= 入口 =========================
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool created;
            System.Threading.Mutex mutex = new System.Threading.Mutex(true, "QuickPanelSingleInstance_9F2C", out created);
            if (!created)
            {
                MessageBox.Show("一步已经在运行了，看屏幕右下角的托盘图标。", "一步",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // 全局异常兜底：没被局部捕获的异常写进日志，不让程序直接闪退
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs ue)
            {
                try { CrashLog(ue.ExceptionObject as Exception); } catch { }
            };
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs te)
            {
                try { CrashLog(te.Exception); } catch { }
            };
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

            Dpi.Init();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new LauncherApp(args));
            GC.KeepAlive(mutex);
        }

        static void CrashLog(Exception ex)
        {
            try
            {
                string f = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "崩溃日志.log");
                string line = DateTime.Now.ToString("MM-dd HH:mm:ss") + "  "
                    + (ex == null ? "(未知异常)" : ex.GetType().Name + ": " + ex.Message + "\r\n" + ex.StackTrace)
                    + "\r\n";
                File.AppendAllText(f, line, Encoding.UTF8);
            }
            catch { }
        }
    }
}
