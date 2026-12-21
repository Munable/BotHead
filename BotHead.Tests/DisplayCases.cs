using System.Diagnostics;
using System.Drawing;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static void DisplayCases()
    {
        Rectangle area = new(-1600, 0, 3520, 1080);
        (nint, Rectangle) left = (782691, new(-1600, 0, 1600, 900)), right = (637743, new(0, 0, 1920, 1080));
        (nint, Rectangle) below = (782691, new(-1600, 180, 1600, 900));
        var top = DisplayLayout.Build(area, [left, right], out var parts);
        var bottom = DisplayLayout.Build(area, [right, below], out var moved);
        Check(parts is [{ X: 0, Y: 0, Primary: false }, { X: 1600, Y: 0, Primary: true }] &&
            top.Valid && bottom.Valid && top.Area == bottom.Area && top != bottom &&
            top == DisplayLayout.Build(area, [right, left], out _) &&
            top != DisplayLayout.Build(area, [(637743, left.Item2), (782691, right.Item2)], out _),
            "同一外框内屏幕上下错位或显示器互换均使布局标识失效，枚举顺序变化无影响");
        Check(!DisplayLayout.Build(area, [left, left], out _).Valid &&
            !DisplayLayout.Build(area, [left, (777, new Rectangle(-10, 0, 1930, 1080))], out _).Valid &&
            !DisplayPart.Valid(3520, 1080, [null!, parts![1]]) &&
            !DisplayPart.Valid(3520, 1080, [parts[0], new(int.MaxValue, 17, 2, 100, true)]) &&
            !DisplayPart.Valid(3520, 1080, [parts[0], parts[1] with { Primary = false }]) &&
            !DisplayPart.Valid(3520, 1080, [parts[0], parts[1] with { W = 100 }]) &&
            !DisplayPart.Valid(3520, 1080, [parts[0], parts[1] with { X = 1590, W = 1930 }]),
            "重叠、越界、缺失和无主屏的布局均不能生成控制依据");
        Check(DisplayPart.Hit(0, 0, 3520, 1080, parts) && !DisplayPart.Hit(0, 65535, 3520, 1080, parts) &&
            !DisplayPart.Hit(0, 0, 3520, 1080, moved) && DisplayPart.Hit(0, 65535, 3520, 1080, moved) &&
            DisplayPart.Hit(65535, 65535, 3520, 1080, moved) && !DisplayPart.Hit(-1, 2, 3520, 1080, null),
            "负坐标副屏错开留下的空白不产生鼠标动作，主屏和副屏外缘可用");
        long now = 7000;
        var proof = new DesktopProof(() => now);
        string id = proof.Mint(top);
        proof.Consume(id, top);
        var old = proof.Mint(top);
        proof.Mint(bottom);
        proof.Mint(top);
        Check(!proof.Current(top) && Denied(() => proof.Consume(old, top)) && proof.Mint(default) == "",
            "显示器在两次输入间换位又恢复，旧控制和未用过的凭据全部失效");
        proof.Consume(proof.Mint(top), top);
        now += 3500;
        var fresh = proof.Mint(top);
        Check(!proof.Current(top) && fresh.Length == 32 && proof.Mint(top, now - 3500) == "" &&
            proof.Mint(top, now + 1) == "", "超过采集期限后的首帧不能续上旧接管，过时或未来的帧不签发凭据");
        proof.Consume(fresh, top);
        now -= 1;
        Check(!proof.Current(top), "计时倒退后不延用旧控制");
        var packet = Obj(new Frame([9], 3520, 1080, Now, 0, 0, Displays: parts) { Layout = top, Sampled = 782691 });
        Check(packet.As<Frame>().Displays!.SequenceEqual(parts) && !packet.ToJsonString().Contains("782691") &&
            packet["layout"] == null && packet["sampled"] == null && packet["displays"]![0]!["bounds"] == null &&
            Obj(new Frame([9], 320, 180, Now, 0, 0))["displays"] == null, "整机帧只发送相对几何，不发送硬件标识、句柄或本机采样计时，单屏省略该字段");

        // Geometry inspection has no dependency on a desktop screenshot.
        var own = DisplayLayout.Read(out var displays);
        var clock = Stopwatch.StartNew();
        int matches = 0;
        for (int i = 0; i < 1000; i++)
            if (DisplayLayout.Current == own)
                matches++;
        Console.WriteLine($"Displays {displays?.Length ?? 1}, 1000 samples in {clock.ElapsedMilliseconds} ms");
        Check(matches == 1000 && own.Valid && DisplayPart.Valid(own.Area.Width, own.Area.Height, displays) &&
            DisplayLayout.Hit(65535, 65535) == DisplayPart.Hit(65535, 65535, own.Area.Width, own.Area.Height, displays),
            "本机显示器布局连续读取一千次，虚拟桌面末端与 Windows 显示器边界一致");
    }
}
