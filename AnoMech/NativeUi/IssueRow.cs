using System;
using System.Drawing;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Localization;
using AnoMech.Windows;

namespace AnoMech.NativeUi;

// One mistake in a list: when, who and why, with where it happened in small print underneath.
internal readonly record struct IssueRow(string Time, string Text, string? Place, float TextHeight)
{
    private const float TextSize = 13f;
    private const float PlaceHeight = 16f;
    private const float Padding = 10f;

    public float Height => TextHeight + (Place == null ? 0f : PlaceHeight) + Padding;

    public static IssueRow Of(NativeCanvas canvas, RunIssue issue, float width, string timeFormat)
    {
        var text = TextOf(issue);
        return new IssueRow($"{issue.Time.ToString(timeFormat)}s", text, PlaceOf(issue.Position), canvas.Measure(text, TextSize, wrapWidth: width).Height);
    }

    // `area` starts at the time; the text begins `timeWidth` further in.
    public void Paint(NativeCanvas canvas, RectangleF area, float timeWidth, Vector4 ink, Vector4 muted)
    {
        var text = new RectangleF(area.X + timeWidth, area.Y + Padding / 2f, area.Width - timeWidth, TextHeight);
        canvas.Text(Time, new RectangleF(area.X, text.Y, timeWidth, 18f), 12f, muted);
        canvas.Text(Text, text, TextSize, ink, wrap: true);
        if (Place != null) canvas.Text(Place, new RectangleF(text.X, text.Bottom, text.Width, PlaceHeight), 11f, muted);
    }

    // Only the direction in front is a word; the distance and coordinates stay as recorded.
    internal static string? PlaceOf(string? position)
    {
        if (position == null) return null;
        var words = position.Split(' ', 2);
        words[0] = ZhTw.Text(words[0]);
        return string.Join(' ', words);
    }

    internal static string TextOf(RunIssue issue)
    {
        // A recorded death names the player "You" without marking the issue as theirs.
        var target = issue.Target != null && (issue.IsPlayer || issue.Target == "You") ? "你" : issue.Target;
        var role = Enum.TryParse<PartyRole>(issue.Role, out var seat) ? MainWindow.SetRoleLabel(seat) : issue.Role;
        var who = target == null ? role : role == null ? target : $"{target}（{role}）";
        var reason = ZhTw.Text(issue.Reason);
        return who == null ? reason : $"{who}　{reason}";
    }
}
