using System.Collections.Generic;
using System.Drawing;
using System.Numerics;
using AnoMech.Core.Game;

namespace AnoMech.NativeUi;

// The run's recorded mistakes, the player's own in yellow, following the newest.
internal sealed class IssuesPanel(bool collapsed) : NativePanel(new Vector2(440f, 340f), collapsed)
{
    private const float TimeWidth = 62f;
    private static readonly Vector4 PlayerColor = new(1f, 0.8f, 0.3f, 1f);

    private readonly ScrollArea list = new("list");
    private readonly List<IssueRow> rows = [];
    private IReadOnlyList<RunIssue> issues = [];
    private int count;
    private bool recording;
    private int followed;

    protected override IReadOnlyList<ScrollArea> ScrollAreas => [list];

    public float Scroll => list.At;

    public override void ReleasePointer()
    {
        base.ReleasePointer();
        followed = 0;
    }

    protected override void Refresh()
    {
        // Every run starts a list of its own, so its first entry tells the runs apart.
        var next = Plugin.Game.PracticeIssues;
        var sameRun = next.Count > 0 && count > 0 && ReferenceEquals(next[0], issues[0]);
        if (next.Count == count && (sameRun || count == 0) && recording == Plugin.Config.KeepGoingAfterHits) return;
        if (!sameRun)
        {
            rows.Clear();
            followed = 0;
        }
        (issues, count, recording) = (next, next.Count, Plugin.Config.KeepGoingAfterHits);
        Dirty = true;
    }

    protected override void PaintHeaderText(NativeCanvas canvas)
        => canvas.Text($"失誤記錄（{count}）", new RectangleF(20f, 0f, Size.X - 110f, HeaderHeight), 15f, Ink, bold: true);

    protected override void PaintBody(NativeCanvas canvas)
    {
        var card = new RectangleF(8f, HeaderHeight, Size.X - 16f, Size.Y - HeaderHeight - 8f);
        canvas.Fill(card, 10f, Card);
        if (count == 0)
        {
            canvas.Text(recording ? "目前沒有失誤" : "開啟無敵模式後，失誤會列在這裡", card, 14f, Muted, center: true);
            return;
        }
        var width = card.Width - 32f - TimeWidth;
        for (var i = rows.Count; i < count; i++) rows.Add(IssueRow.Of(canvas, issues[i], width, "F2"));
        list.Area = RectangleF.Inflate(card, 0f, -6f);
        var height = 0f;
        foreach (var row in rows) height += row.Height;
        SetContent(list, height);
        if (count > followed) JumpTo(list, list.Overflow);
        followed = count;

        var outer = PushClip(canvas, list.Area);
        var y = list.Area.Y - ScrollPosition(list);
        for (var i = 0; i < count; i++)
        {
            var row = new RectangleF(card.X + 16f, y, width + TimeWidth, rows[i].Height);
            y = row.Bottom;
            if (row.Bottom < list.Area.Top || row.Top > list.Area.Bottom) continue;
            rows[i].Paint(canvas, row, TimeWidth, issues[i].IsPlayer ? PlayerColor : Ink, Muted);
        }
        PaintEdgeFade(canvas, list, Card);
        PaintScrollbar(canvas, list);
        PopClip(canvas, outer);
    }
}
