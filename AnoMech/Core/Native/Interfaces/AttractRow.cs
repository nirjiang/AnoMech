using System;
using System.Numerics;

namespace AnoMech.Core.Native.Interfaces;

// Direction: 0 toward the source; the others aren't used by anything here.
public sealed record AttractRow(uint Id, float MaxDistance, float Speed, float MinRemainingDistance, byte Direction, bool UseDistanceBetweenHitboxes)
{
    // Where one at `position` ends up drawn in straight at `source`, or null if it doesn't move: on the
    // source, already within the remaining distance, or a direction not modelled.
    public Vector3? DrawnTo(Vector3 position, float radius, Vector3 source, float sourceRadius)
    {
        if (Direction != 0 || Speed <= 0f) return null;
        var offset = new Vector2(position.X - source.X, position.Z - source.Z);
        var length = offset.Length();
        var remaining = MinRemainingDistance + (UseDistanceBetweenHitboxes ? radius + sourceRadius : 0f);
        var travel = MathF.Min(MaxDistance, length - remaining);
        if (length < 1e-3f || travel <= 0f) return null;
        var step = offset / length * travel;
        return position - new Vector3(step.X, 0f, step.Y);
    }
}
