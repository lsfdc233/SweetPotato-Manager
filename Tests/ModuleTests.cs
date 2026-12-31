// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.IO.Compression;
using System.Numerics;
using SweetPotatoManager.Services;
using SweetPotatoModule;

internal static class ModuleTests
{
    internal static void Run(string root, Action<bool, string> check)
    {
        Directory.CreateDirectory(root);
        var catalog = new ToolModules(Path.Combine(root, "models"));
        var archive = Path.Combine(root, "完全任意的名字.ZIP");
        const string metadata = "uuid: 24c6e957-698c-46bc-9334-b650b26cc10e\nname: 示例\nversion: 1.0.0\nauthor: A\ndescription: 测试";
        void Zip(string yaml, string entry)
        {
            using var stream = File.Create(archive);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
            using (var writer = new StreamWriter(zip.CreateEntry("metadata.yaml").Open())) writer.Write(yaml);
            using (var writer = new StreamWriter(zip.CreateEntry(entry).Open())) writer.Write("extra");
        }
        bool Denied()
        {
            try { catalog.Install(archive); return false; }
            catch (InvalidDataException) { return true; }
        }
        foreach (var name in new[] { "../outside", "a/../../outside", @"..\outside", @"C:\tmp\x", "CON.txt", "metadata.YAML", "foo:stream" })
        {
            Zip(metadata, name);
            check(Denied() && !catalog.Installed().Any(), "ZIP member rejected: " + name);
        }
        Zip(metadata.Replace("24c6e957", "DEMO"), "other");
        check(Denied() && !Directory.EnumerateDirectories(Path.Combine(root, "models")).Any(), "Invalid UUID leaves no partial module");
        Zip(metadata + "\nname: Duplicate", "other");
        check(Denied(), "Duplicate YAML key rejected");
        Zip(metadata, "assets/其他");
        var installed = catalog.Install(archive);
        check(installed.Name == "示例" && Path.GetFileName(installed.Folder) == "24c6e957698c46bc9334b650b26cc10e" &&
              File.ReadAllText(Path.Combine(installed.Folder, "assets/其他")) == "extra", "Module identity comes from metadata, extra content retained");
        check(Denied() && catalog.Installed().Single() == installed, "UUID collisions never overwrite modules");

        var scene = Scene.Example();
        float duration = scene.LiftTime;
        scene.Split(-1, 0, .45f);
        check(scene.Rise[0].Nodes[^1] == scene.Rise[1].Nodes[0] && Math.Abs(scene.LiftTime - duration) < .001,
            "Rise split preserves path continuity and total animation time");
        scene.Rise[1].Move(Vector3.One);
        scene.Join(1);
        check(scene.Rise[0].Nodes[^1] == scene.Rise[1].Nodes[0] && scene.Rise[1].Nodes[^1] == scene.Rise[2].Nodes[0],
            "Editing a middle rise segment updates both joins");
        var clone = Scene.Load(scene.Serialize());
        check(clone.Frames.Count == 3 && clone.Frames[0][0].Id == scene.Frames[2][0].Id, "Project preserves keyframe identities");
        var animation = new Animation(clone);
        check(animation.Sample(.1f).Any() && animation.Sample(.1f).All(p => p.Color == clone.Rise[0].Color) &&
              animation.Sample(animation.Duration).All(p => p.Light < .001f), "Rise ordering, hold and fade");

        var shape = new Scene();
        var origin = new Vector3(4, 3, 2);
        shape.Frames[0].Add(new Figure { Shape = Form.Point, Nodes = [origin] });
        shape.AddSecond();
        shape.Frames[1][0].ConvertTo(Form.Stroke);
        shape.AddSecond();
        shape.Frames[2][0].ConvertTo(Form.Plane);
        shape.AddSecond();
        shape.Frames[3][0].ConvertTo(Form.Box);
        shape.Frames[3][0].Density[1] = 6;
        check(shape.Frames[2][0].Density[1] == 3 && shape.Frames[0][0].Nodes.Count == 1,
            "Independent keyframe nodes and per-face densities");
        var grow = new Animation(shape);
        check(grow.Sample(0).All(p => p.Position == origin) && Math.Abs(grow.Sample(.5f).Max(p => p.Position.X) - 5.5f) < .01f,
            "Point grows to a line in one second from its true coordinate");
        check(grow.Sample(1.5f).Max(p => p.Position.Y) == 4.5f && grow.Sample(2.5f).Max(p => p.Position.Z) == 3.5f,
            "Line to plane and plane to solid interpolate from existing geometry");
        var lines = new Scene();
        lines.Frames[0].Add(new() { Nodes = [Vector3.Zero, Vector3.UnitX * 8] });
        lines.AddSecond();
        lines.Split(1, 0, .25f);
        lines.Frames[1][1].Move(Vector3.UnitY * 2);
        var move = new Animation(Scene.Load(lines.Serialize()));
        check(lines.Frames[0].Count == 1 && lines.Frames[1].Count == 2 && move.Sample(.5f).Any(p =>
            Vector3.Distance(p.Position, new Vector3(8, 1, 0)) < .001f), "Stroke splitting keeps earlier keyframes unchanged and aligns animation");
        var camera = new Projection { Yaw = .52f, Pitch = .31f, Origin = new(300, 160) };
        foreach (var plane in Enum.GetValues<WorkPlane>())
        {
            var actual = camera.Unproject(camera.Map(origin), plane, Vector3.Dot(origin, Projection.Normal(plane)), false);
            check(actual != null && Vector3.Distance(actual.Value, origin) < .001f, $"3D inverse projection {plane}");
        }
        camera.Pitch = camera.Yaw = 0;
        check(camera.Map(origin) == new Vector2(420, 70) && camera.Map(origin + Vector3.UnitZ) == camera.Map(origin), "Front camera faces XY from positive Z");
    }
}
