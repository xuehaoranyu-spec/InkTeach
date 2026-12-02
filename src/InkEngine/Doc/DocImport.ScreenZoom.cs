// [职责] 「屏幕放大」：点一下放大镜 → 冻结当前屏幕 → 滚轮 / 双指缩放 → 照常书写。
// [测试] 无自动化（需要真实屏幕）；手测见 docs/feature-specs.md「屏幕放大」

using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using InkLocalization;

namespace InkEngine;

public partial class InkEngine
{
    // ======================================================================
    //  屏幕放大（Screen Zoom）
    //
    //  参考：Sysinternals ZoomIt 的 "Zoom" 模式（Ctrl+1）——按下时**冻结**当前屏幕，
    //  在冻结的画面上缩放 / 平移 / 书写，Esc 或再次触发即退出，回到实时屏幕。
    //  搬过来的：冻结一帧、放大后仍可书写、再点一次退出。
    //  不搬的：ZoomIt 的"实时放大（Live Zoom）"——要持续抓屏 + 输入坐标反算，延迟与 DPI 风险大，
    //          且本机无 Windows 无法验收；用户 2026-12-02 选了"冻结屏幕、在冻结图上写"。
    //  我们的差异：**不新写相机**——冻结画面当作一页"图片文档"打开，直接复用文档相机：
    //    · 滚轮缩放（围绕指针，不用按 Ctrl）→ HandleWheel
    //    · 双指捏合缩放 / 放大后双指平移 → DocImport.Pan.cs（原有）
    //    · 笔 / 橡皮 / 图形等书写工具照常工作（打开后默认切到笔）
    //  冻结画面是临时 PNG，退出时删除；这一页的墨迹**不落盘、不进最近文档**。
    // ======================================================================

    /// <summary>当前是否处在"屏幕放大"（冻结屏幕的文档）。</summary>
    internal bool ScreenZoomActive => _screenZoomTemp != null && DocView.IsOpen;

    private string _screenZoomTemp;

    /// <summary>进入时的初始倍率。</summary>
    private const float ScreenZoomStart = 2f;

    /// <summary>放大镜按钮：没在放大 → 冻结并放大；已在放大 → 退出（同一格切换）。</summary>
    internal void ToggleScreenZoomFromUi()
    {
        if (ScreenZoomActive) { ExitScreenZoom(); return; }
        EnterScreenZoom();
    }

    private void EnterScreenZoom()
    {
        if (DocView.IsOpen) { SetInkStatus(Loc.Tr("请先关闭当前文档，再使用屏幕放大")); return; }
        if (PptMode) { SetInkStatus(Loc.Tr("放映中请用 PPT 自己的放大")); return; }
        if (BoardOn) { SetInkStatus(Loc.Tr("白板上不能用屏幕放大")); return; }

        int w = Native.GetSystemMetrics(0);      // 主屏物理像素（文档页就锚在主屏上）
        int h = Native.GetSystemMetrics(1);
        byte[] bgra;
        try
        {
            using (ScreenCapture.HiddenOverlay(OverlayHandles()))
                bgra = ScreenCapture.Grab(0, 0, w, h);
        }
        catch (Exception ex) { Console.WriteLine("[屏幕放大] 抓屏异常：" + ex.Message); bgra = null; }
        if (bgra == null) { SetInkStatus(Loc.Tr("屏幕放大失败：抓不到屏幕")); return; }

        string path = null;
        try
        {
            path = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                $"InkTeach-screenzoom-{Environment.ProcessId}-{Environment.TickCount64}.png");
            SaveBgraAsPng(bgra, w, h, path);
        }
        catch (Exception ex)
        {
            Console.WriteLine("[屏幕放大] 写临时图失败：" + ex.Message);
            TryDeleteTemp(path);
            SetInkStatus(Loc.Tr("屏幕放大失败：写不了临时文件"));
            return;
        }

        string err = OpenImageDocument(new[] { path }, recordRecent: false);
        if (err != null) { TryDeleteTemp(path); SetInkStatus(Loc.T("屏幕放大失败：{0}", err)); return; }

        _screenZoomTemp = path;
        DocStoreKey = "";                       // 冻结画面的墨迹不落盘（临时图，下次不会再有）
        PrepareAnnotateAfterOpen();             // 退穿透 + 切到笔：放大后马上能写
        SetDocZoomFromUi(ScreenZoomStart);      // 围绕屏幕中心放大
        SetInkStatus(Loc.Tr("屏幕放大：滚轮或双指缩放，可直接书写；再点放大镜退出"));
        Console.WriteLine($"[屏幕放大] 进入（{w}×{h}，{ScreenZoomStart * 100:F0}%）");
    }

    /// <summary>退出屏幕放大：关文档（相机复位、回实时桌面）+ 删临时图。</summary>
    internal void ExitScreenZoom()
    {
        if (_screenZoomTemp == null) return;
        CloseDocument();                        // 临时图由 CloseDocument 在释放缓存之后删
        Console.WriteLine("[屏幕放大] 已退出");
    }

    private static void SaveBgraAsPng(byte[] bgra, int w, int h, string path)
    {
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try
        {
            int rowBytes = w * 4;
            for (int y = 0; y < h; y++)
                Marshal.Copy(bgra, y * rowBytes, data.Scan0 + y * data.Stride, rowBytes);
        }
        finally { bmp.UnlockBits(data); }
        bmp.Save(path, ImageFormat.Png);
    }

    private static void TryDeleteTemp(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try { System.IO.File.Delete(path); } catch { /* 临时文件，删不掉留给系统清理 */ }
    }
}
