// =====================================================================
//  一步 · 截图取字 / 截图转表格 的识别小助手
//  为什么单独一个 exe：系统 OCR 的组件一旦加载就会一直驻留在进程里，
//  放进主程序会让常驻内存涨十几二十兆。做成独立小程序，识别完立刻退出，
//  主程序的内存一点不受影响。
//  用法：yibuOcr.exe <图片路径> <结果文本路径> [text|table]
//        text （默认）按行输出文字
//        table        按文字块的位置对齐成列，列之间用制表符，粘到 Excel 就是表格
//  成功：把结果写进结果文件
//  失败：把 "ERR:原因" 写进结果文件
// =====================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Globalization;

class YibuOcr
{
    static int Main(string[] args)
    {
        if (args.Length < 2) return 2;
        string img = args[0];
        string outp = args[1];
        string mode = (args.Length > 2) ? args[2].Trim().ToLower() : "text";

        try
        {
            Task<string> task = Recognize(img, mode);
            if (!task.Wait(20000))
            {
                Write(outp, "ERR:识别超时，请重试");
                return 3;
            }
            Write(outp, task.Result);
            return 0;
        }
        catch (Exception ex)
        {
            Exception e = ex;
            while (e.InnerException != null) e = e.InnerException;
            Write(outp, "ERR:" + e.Message);
            return 1;
        }
    }

    static void Write(string path, string text)
    {
        try { File.WriteAllText(path, text, new UTF8Encoding(false)); } catch { }
    }

    static async Task<string> Recognize(string path, string mode)
    {
        // 选引擎：优先中文，其次系统里任意一个已安装的识别语言
        OcrEngine engine = null;
        foreach (Language lang in OcrEngine.AvailableRecognizerLanguages)
        {
            string tag = lang.LanguageTag.ToLower();
            if (tag.StartsWith("zh-hans") || tag.StartsWith("zh-cn"))
            {
                engine = OcrEngine.TryCreateFromLanguage(lang);
                if (engine != null) break;
            }
        }
        if (engine == null)
        {
            foreach (Language lang in OcrEngine.AvailableRecognizerLanguages)
            {
                engine = OcrEngine.TryCreateFromLanguage(lang);
                if (engine != null) break;
            }
        }
        if (engine == null)
            throw new Exception("这台电脑没有安装 Windows 的 OCR 语言包。到「设置 → 时间和语言 → 语言」里给中文加装「光学字符识别」即可");

        StorageFile file = await StorageFile.GetFileFromPathAsync(path);
        using (var stream = await file.OpenAsync(FileAccessMode.Read))
        {
            BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream);
            SoftwareBitmap bmp = await decoder.GetSoftwareBitmapAsync();
            OcrResult result = await engine.RecognizeAsync(bmp);

            if (mode == "table") return BuildTable(result);

            // 注意：不能用 result.Text —— 它把多行用空格连成了一行，换行全丢了。
            // 按 Lines 一行一条，行内按每个词的位置拼。
            double h = MedianHeight(result);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < result.Lines.Count; i++)
            {
                List<Cell> parts = new List<Cell>();
                foreach (OcrWord w in result.Lines[i].Words)
                {
                    Cell c = FromWord(w);
                    if (c != null) parts.Add(c);
                }
                if (parts.Count == 0) continue;
                SortByX1(parts);
                if (sb.Length > 0) sb.Append("\r\n");
                sb.Append(Cleanup(JoinCells(parts, h)));
            }
            return sb.ToString().Trim();
        }
    }

    // =================================================================
    //  拼一行字：靠两个词之间的像素空隙判断要不要补空格。
    //  比按"中文/英文"猜可靠得多 —— 系统 OCR 常把 "12500.00" 拆成
    //  "12500" "." "00" 三段，如果按字数类型补空格就会变成 "12500 . 00"。
    // =================================================================
    static string JoinCells(List<Cell> parts, double h)
    {
        StringBuilder sb = new StringBuilder();
        double prevX2 = 0;
        bool first = true;
        for (int i = 0; i < parts.Count; i++)
        {
            Cell c = parts[i];
            string t = c.Text;
            if (t == null || t.Length == 0) continue;
            if (!first && sb.Length > 0)
            {
                double gap = c.X1 - prevX2;
                char prev = sb[sb.Length - 1];
                char next = t[0];
                bool tight = gap <= Math.Max(h * 0.28, 1.5);
                // 数字与数字之间即使被 OCR 拆开也不能补空格（DD2026121 1 → DD20261211）
                if (char.IsDigit(prev) && char.IsDigit(next)) tight = true;
                // 中文之间、标点旁边，都不补空格
                if (!tight && !IsWide(prev) && !IsWide(next) && !IsPunct(prev) && !IsPunct(next))
                    sb.Append(' ');
            }
            sb.Append(t);
            prevX2 = c.X2;
            first = false;
        }
        return sb.ToString();
    }

    // =================================================================
    //  转表格：系统 OCR 除了文字，还给出每个词在图片里的位置。
    //  利用位置做三件事：
    //    1) 行的竖直中心差不多 → 同一行
    //    2) 同一行里两个词之间空得不多 → 同一个单元格
    //    3) 每一列的字大致落在同一条竖线上 → 相邻两列之间会有一条从上到下的空白缝
    //  第 3 步用「把所有单元格的横向范围投到一根轴上，找没人占的竖缝」来实现，
    //  比按固定位置切列稳得多：列宽不等、有合并单元格都不怕。
    // =================================================================

    class Cell
    {
        public string Text;
        public double X1, X2, Y1, Y2;
        public List<Cell> Parts;      // 一个单元格里由哪几段词组成
        public double CX { get { return (X1 + X2) / 2; } }
        public double CY { get { return (Y1 + Y2) / 2; } }
    }

    static Cell FromWord(OcrWord w)
    {
        string t = w.Text;
        if (t == null || t.Length == 0) return null;
        Rect r = w.BoundingRect;
        Cell c = new Cell();
        c.Text = t;
        c.X1 = r.X; c.X2 = r.X + r.Width;
        c.Y1 = r.Y; c.Y2 = r.Y + r.Height;
        return c;
    }

    static string BuildTable(OcrResult result)
    {
        // 1) 把所有词连同位置收集起来
        List<Cell> words = new List<Cell>();
        foreach (OcrLine line in result.Lines)
            foreach (OcrWord w in line.Words)
            {
                Cell c = FromWord(w);
                if (c != null) words.Add(c);
            }
        if (words.Count == 0) return "";

        double h = MedianHeight(result);
        if (h < 1) h = 1;

        // 2) 按竖直中心分行
        SortByCy(words);
        double rowTol = Math.Max(h * 0.55, 4);
        List<List<Cell>> rows = new List<List<Cell>>();
        List<double> rowCy = new List<double>();
        for (int wi = 0; wi < words.Count; wi++)
        {
            Cell w = words[wi];
            int hit = -1;
            for (int i = 0; i < rows.Count; i++)
            {
                if (Math.Abs(rowCy[i] - w.CY) <= rowTol) { hit = i; break; }
            }
            if (hit < 0)
            {
                List<Cell> r0 = new List<Cell>();
                r0.Add(w);
                rows.Add(r0);
                rowCy.Add(w.CY);
            }
            else
            {
                int n = rows[hit].Count;
                rowCy[hit] = (rowCy[hit] * n + w.CY) / (n + 1);
                rows[hit].Add(w);
            }
        }

        // 3) 行内横向合并成单元格（空隙小的算同一格）
        double mergeGap = Math.Max(h * 0.85, 7);
        List<List<Cell>> cells = new List<List<Cell>>();
        for (int i = 0; i < rows.Count; i++)
        {
            List<Cell> list = rows[i];
            SortByX1(list);
            List<Cell> merged = new List<Cell>();
            Cell cur = null;
            for (int k = 0; k < list.Count; k++)
            {
                Cell w = list[k];
                if (cur != null && (w.X1 - cur.X2) <= mergeGap)
                {
                    cur.Parts.Add(w);
                    if (w.X2 > cur.X2) cur.X2 = w.X2;
                    if (w.Y1 < cur.Y1) cur.Y1 = w.Y1;
                    if (w.Y2 > cur.Y2) cur.Y2 = w.Y2;
                }
                else
                {
                    cur = new Cell();
                    cur.X1 = w.X1; cur.X2 = w.X2; cur.Y1 = w.Y1; cur.Y2 = w.Y2;
                    cur.Parts = new List<Cell>();
                    cur.Parts.Add(w);
                    merged.Add(cur);
                }
            }
            cells.Add(merged);
        }

        // 4) 找竖缝 → 定列数
        double minX = double.MaxValue, maxX = double.MinValue;
        for (int i = 0; i < cells.Count; i++)
            for (int k = 0; k < cells[i].Count; k++)
            {
                Cell c = cells[i][k];
                if (c.X1 < minX) minX = c.X1;
                if (c.X2 > maxX) maxX = c.X2;
            }
        int span = (int)Math.Ceiling(maxX - minX) + 2;
        if (span < 4) span = 4;
        bool[] cover = new bool[span];
        for (int i = 0; i < cells.Count; i++)
            for (int k = 0; k < cells[i].Count; k++)
            {
                Cell c = cells[i][k];
                int a = (int)Math.Floor(c.X1 - minX);
                int b = (int)Math.Ceiling(c.X2 - minX);
                if (a < 0) a = 0;
                if (b > span - 1) b = span - 1;
                for (int x = a; x <= b; x++) cover[x] = true;
            }

        double gapTol = Math.Max(h * 0.45, 5);   // 比这个还宽的空白缝，才认为换列
        List<double> boundaries = new List<double>();
        int run = 0;
        for (int x = 0; x < span; x++)
        {
            if (!cover[x]) { run++; continue; }
            if (run >= gapTol) boundaries.Add(minX + x - run / 2.0);
            run = 0;
        }
        // 末尾的空白不算缝（那是右边距）

        int cols = boundaries.Count + 1;

        // 5) 一行一行拼出来
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < cells.Count; i++)
        {
            string[] slot = new string[cols];
            for (int k = 0; k < cells[i].Count; k++)
            {
                Cell c = cells[i][k];
                int col = 0;
                for (int b = 0; b < boundaries.Count; b++)
                    if (c.CX > boundaries[b]) col = b + 1;
                string add = Cleanup(JoinCells(c.Parts, h));
                if (add.Length == 0) continue;
                slot[col] = (slot[col] == null) ? add : slot[col] + " " + add;
            }
            StringBuilder line = new StringBuilder();
            for (int c = 0; c < cols; c++)
            {
                if (c > 0) line.Append('\t');
                line.Append(slot[c] == null ? "" : slot[c]);
            }
            string s = line.ToString().TrimEnd('\t');
            if (s.Trim().Length == 0) continue;
            if (sb.Length > 0) sb.Append("\r\n");
            sb.Append(s);
        }
        return sb.ToString().Trim();
    }

    static double MedianHeight(OcrResult result)
    {
        List<double> hs = new List<double>();
        foreach (OcrLine line in result.Lines)
            foreach (OcrWord w in line.Words)
                hs.Add(w.BoundingRect.Height);
        if (hs.Count == 0) return 12;
        hs.Sort();
        return hs[hs.Count / 2];
    }

    static void SortByCy(List<Cell> list)
    {
        for (int i = 1; i < list.Count; i++)
        {
            Cell t = list[i];
            int j = i - 1;
            while (j >= 0 && list[j].CY > t.CY) { list[j + 1] = list[j]; j--; }
            list[j + 1] = t;
        }
    }

    static void SortByX1(List<Cell> list)
    {
        for (int i = 1; i < list.Count; i++)
        {
            Cell t = list[i];
            int j = i - 1;
            while (j >= 0 && list[j].X1 > t.X1) { list[j + 1] = list[j]; j--; }
            list[j + 1] = t;
        }
    }

    // 系统 OCR 会在每个汉字之间塞一个空格（它按"词"切分），直接拿去用会变成
    // "一 步 快 捷 轮 盘"。这里再把中文与中文之间的空格去掉。
    // 另外把夹在数字中间的全角标点（１２５００．００）换回半角，粘进 Excel 才算数字。
    static string Cleanup(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = s.Replace("\r\n", "\n").Replace('\r', '\n');
        StringBuilder sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == ' ' && sb.Length > 0)
            {
                char prev = sb[sb.Length - 1];
                char next = (i + 1 < s.Length) ? s[i + 1] : '\0';
                if (IsWide(prev) && IsWide(next)) continue;      // 汉字 空格 汉字
                if (prev == ' ' && next == ' ') continue;         // 连续空格压成一个
                if (prev == ' ' && IsWide(next)) continue;
                if (IsWide(prev) && next == ' ') continue;
            }
            sb.Append(c);
        }

        // 数字中间的全角标点 → 半角
        string t2 = sb.ToString();
        StringBuilder numb = new StringBuilder(t2.Length);
        for (int i = 0; i < t2.Length; i++)
        {
            char c = t2[i];
            bool around = i > 0 && i + 1 < t2.Length
                && char.IsDigit(t2[i - 1]) && char.IsDigit(t2[i + 1]);
            if (around)
            {
                if (c == '．' || c == '。') c = '.';
                else if (c == '，') c = ',';
                else if (c == '：') c = ':';
                else if (c == '－' || c == '—') c = '-';
                else if (c == '％') c = '%';
            }
            numb.Append(c);
        }

        // 行首行尾空格去掉
        string[] lines = numb.ToString().Split('\n');
        StringBuilder outp = new StringBuilder();
        for (int i = 0; i < lines.Length; i++)
        {
            string t = lines[i].Trim();
            if (i > 0) outp.Append("\r\n");
            outp.Append(t);
        }
        return outp.ToString().Trim();
    }

    // 标点：旁边不需要空格
    static bool IsPunct(char c)
    {
        if (c == ' ' || c == '\t' || c == '\n') return true;
        if (".,:;!?/\\|-–—_+=*%()[]{}<>\"'`~@#$^&".IndexOf(c) >= 0) return true;
        if (c >= 0x3000 && c <= 0x303F) return true;   // 中文标点
        if (c >= 0xFF01 && c <= 0xFF65) return true;   // 全角符号
        return false;
    }

    // 中日韩文字（含全角），只用来判断"相邻不补空格"
    static bool IsWide(char c)
    {
        if (c >= 0x4E00 && c <= 0x9FFF) return true;   // 汉字
        if (c >= 0x3400 && c <= 0x4DBF) return true;   // 汉字扩展
        if (c >= 0x3000 && c <= 0x303F) return true;   // 中文标点
        if (c >= 0xFF00 && c <= 0xFFEF) return true;   // 全角
        if (c >= 0x2E80 && c <= 0x2EFF) return true;   // 部首
        return false;
    }
}
