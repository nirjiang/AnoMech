using System;
using System.Numerics;

namespace AnoMech.NativeUi;

// A form with a fixed title. One that isn't dismissable goes away by itself.
internal sealed class NamedFormPanel(string title, Action describe, Vector2 size, bool collapsed, bool dismissable = true) : FormPanel(size, collapsed)
{
    protected override string Title => title;
    protected override bool CanClose => dismissable;
    protected override bool CanCollapse => dismissable;

    protected override void Describe() => describe();
}
