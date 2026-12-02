// [职责] 「设置 → 工具栏」宫格里拖动图标换顺序（按下记起点 → 超阈值开始拖 → 松手落位并存盘）。
// [测试] 无自动化（需要真实指针）；手测见 docs/feature-specs.md「拖动排序」

using System.Numerics;
using InkEngine;
using Vortice.Direct2D1;
using Vortice.Mathematics;

namespace InkUi;

public sealed partial class FullUi
{
    // ======================================================================
    //  拖动排序（2026-12-02）
    //
    //  参考：iOS / Android 主屏图标重排、Windows「设置 → 任务栏」的拖动换位——
    //  拿起 = 原位留一个空框，真身跟指针；落在哪一格就占那一格的位置，其余顺次让位。
    //  搬过来的：按下不动松手 = 原有的点击（钉 / 取消钉）；移动过阈值才算拖。
    //  不搬的：拖出面板删除 / 跨分组吸附——这里只换位置，不增删格子。
    //  与原点击的兼容：**钉 / 取消钉改在松手时执行**（按下只记起点），没拖就等价于原来的一点。
    // ======================================================================

    /// <summary>按下的格子（Cell 值；-1 = 没有）。</summary>
    private int _chipPress = -1;
    private Vector2 _chipPressPos;
    private bool _chipDragging;
    private Vector2 _chipDragPos;
    /// <summary>当前指针落在的目标显示位置（1..CellOrder.Length-1）。</summary>
    private int _chipDropPos = -1;

    private void ChipDragBegin(int cell, Vector2 p)
    {
        _chipPress = cell;
        _chipPressPos = p;
        _chipDragPos = p;
        _chipDragging = false;
        _chipDropPos = -1;
    }

    /// <summary>清掉拖动状态（面板开关 / 指针离开 / 取消都走这里）。</summary>
    private void ChipDragCancel()
    {
        _chipPress = -1;
        _chipDragging = false;
        _chipDropPos = -1;
    }

    /// <summary>
    /// 按下后移动。返回 true = 这次移动归拖动（调用方不再做悬停）。
    /// 没过阈值时返回 false，让悬停 / 提示照常工作。
    /// </summary>
    private bool ChipDragMove(Vector2 p)
    {
        if (!_chipDragging)
        {
            if (Vector2.Distance(p, _chipPressPos) <= Tokens.DragThreshold) return false;
            _chipDragging = true;
            CancelTipHold();         // 移动 = 拖：长按候选作废
            HideTip();
        }
        _chipDragPos = p;
        _chipDropPos = ChipSlotNear(p);
        Invalidate();
        return true;
    }

    /// <summary>松手：拖过 → 落位并存盘；没拖且还在同一格上 → 钉 / 取消钉。</summary>
    private void ChipDragEnd(float x, float y)
    {
        int cell = _chipPress;
        bool dragged = _chipDragging;
        int drop = _chipDragging ? ChipSlotNear(new Vector2(x, y)) : -1;
        ChipDragCancel();
        if (_tipHoldFired) { Invalidate(); return; }
        if (dragged)
        {
            if (drop > 0 && MoveCellTo(cell, drop)) SavePrefs();
        }
        else if (MoreHitAt(x, y) == MoreHitChip + cell)
        {
            TogglePin(cell);
        }
        Invalidate();
    }

    /// <summary>离指针最近的那一格的显示位置（宫格是 6 列换行，按中心点距离找最稳）。</summary>
    private int ChipSlotNear(Vector2 p)
    {
        int best = -1;
        float bestD = float.MaxValue;
        for (int oi = 1; oi < CellOrder.Length; oi++)
        {
            var r = MoreChipRect(CellOrder[oi]);
            float cx = (r.MinX + r.MaxX) * 0.5f, cy = (r.MinY + r.MaxY) * 0.5f;
            float d = (cx - p.X) * (cx - p.X) + (cy - p.Y) * (cy - p.Y);
            if (d < bestD) { bestD = d; best = oi; }
        }
        return best;
    }

    /// <summary>拖动中的视觉：目标位置描一圈主题色 + 被拖的格子跟着指针（半透明）。</summary>
    private void DrawChipDrag(ID2D1DeviceContext ctx)
    {
        if (!_chipDragging || _chipPress < 0) return;
        if (_chipDropPos > 0 && _chipDropPos < CellOrder.Length)
        {
            var t = MoreChipRect(CellOrder[_chipDropPos]);
            var tr = new RoundedRectangle(new Vortice.RawRectF(t.MinX - 1.5f, t.MinY - 1.5f, t.MaxX + 1.5f, t.MaxY + 1.5f), 9f, 9f);
            ctx.DrawRoundedRectangle(tr, Brush(ctx, Tokens.Accent), 2.2f);
        }
        var home = MoreChipRect(_chipPress);
        float w = home.MaxX - home.MinX, h = home.MaxY - home.MinY;
        var r = new RectF
        {
            MinX = _chipDragPos.X - w * 0.5f, MinY = _chipDragPos.Y - h * 0.5f,
            MaxX = _chipDragPos.X + w * 0.5f, MaxY = _chipDragPos.Y + h * 0.5f,
        };
        var rr = new RoundedRectangle(new Vortice.RawRectF(r.MinX, r.MinY, r.MaxX, r.MaxY), 8f, 8f);
        ctx.FillRoundedRectangle(rr, Brush(ctx, HoverCol));
        ctx.DrawRoundedRectangle(rr, Brush(ctx, Tokens.Accent), 1.4f);
        DrawCellIcon(ctx, _chipPress, r, Tokens.Icon,
                     new Color4(InkCol.R, InkCol.G, InkCol.B, 0.9f),
                     _pinned[_chipPress], _host.State);
    }

    // ---- 自检钩子 ---------------------------------------------------------
    internal bool MoveCellForTest(int cell, int newPos) => MoveCellTo(cell, newPos);
    internal int[] CellOrderForTest => (int[])CellOrder.Clone();
    internal void ApplyCellOrderPrefForTest(string pref) => ApplySavedCellOrder(pref);
    internal string CellOrderPrefForTest => CellOrderPref();
}
