// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Numerics;

namespace SweetPotatoModule;

internal sealed class Projection
{
    public Vector2 Origin;
    public float Scale = 30;
    public float Yaw, Pitch;
    public Vector3 Right => new(MathF.Cos(Yaw), 0, -MathF.Sin(Yaw));
    public Vector3 Forward => new(MathF.Sin(Yaw) * MathF.Cos(Pitch), MathF.Sin(Pitch), MathF.Cos(Yaw) * MathF.Cos(Pitch));
    public Vector3 Up => Vector3.Cross(Forward, Right);

    public Vector2 Map(Vector3 p) => Origin + Scale * new Vector2(Vector3.Dot(Right, p), -Vector3.Dot(Up, p));
    public static Vector3 Normal(WorkPlane plane) => plane switch
    {
        WorkPlane.XZ => Vector3.UnitY, WorkPlane.YZ => Vector3.UnitX, _ => Vector3.UnitZ
    };
    public Vector3? Unproject(Vector2 pixel, WorkPlane plane, float depth, bool snap)
    {
        var n = Normal(plane);
        var denom = Vector3.Dot(n, Forward);
        if (MathF.Abs(denom) < .075f) return null;
        var xy = (pixel - Origin) / Scale;
        var p = Right * xy.X - Up * xy.Y;
        p += Forward * ((depth - Vector3.Dot(p, n)) / denom);
        return snap ? new(MathF.Round(p.X), MathF.Round(p.Y), MathF.Round(p.Z)) : p;
    }

    public static List<Vector3> Rectangle(Vector3 from, Vector3 to, WorkPlane plane, float depth)
    {
        var delta = to - from;
        var axis = plane == WorkPlane.YZ ? Vector3.UnitY : Vector3.UnitX;
        var u = Vector3.Dot(delta, axis) * axis;
        var nodes = new List<Vector3> { from, from + u, to - u };
        if (depth != 0) nodes.Add(from + Normal(plane) * depth);
        return nodes;
    }
}
