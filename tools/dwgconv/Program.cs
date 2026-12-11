// dwgconv — MapDetector から呼ばれる DWG 書き出し (ACadSharp)
//   dwgconv json2dwg <in.json> <out.dwg>   図形 JSON から DWG を直接作る (R2013 / AC1027)
//   dwgconv info <file.dwg>                版・レイヤ・図形数・文字を表示 (確認用)
//   dwgconv dwg2dxf <in.dwg> <out.dxf>     DWG を DXF に戻す (確認用)
// JSON: { "version": "AC1027", "font": "msgothic.ttc",
//         "layers": [ { "name": "MEASURE", "aci": 30, "shapes": [ {type, ...} ] } ] }
//   座標は DXF と同じ (x = 平面直角 Y (東), y = X (北))、角度はラジアン (反時計回り)
//   shape: polyline {pts:[[x,y],...], closed} / circle {c:[x,y], r} / arc {c, r, a0, a1} / point {p} / text {p, text, h, rot}
using System.Text.Json;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using CSMath;

static class Program
{
    static int Main(string[] args)
    {
        try
        {
            if (args.Length >= 3 && args[0] == "json2dwg") { JsonToDwg(args[1], args[2]); return 0; }
            if (args.Length >= 2 && args[0] == "info") { Info(args[1]); return 0; }
            if (args.Length >= 3 && args[0] == "dwg2dxf") { var d = DwgReader.Read(args[1]); DxfWriter.Write(args[2], d, false); return 0; }
            Console.Error.WriteLine("usage: dwgconv json2dwg <in.json> <out.dwg> | info <file.dwg> | dwg2dxf <in.dwg> <out.dxf>");
            return 2;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("ERROR: " + e.Message);
            Console.Error.WriteLine(e.ToString());
            return 1;
        }
    }

    static double D(JsonElement e) => e.GetDouble();
    static XYZ P(JsonElement a) => new XYZ(a[0].GetDouble(), a[1].GetDouble(), 0);
    static string S(JsonElement o, string k, string def) => o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : def;
    static double N(JsonElement o, string k, double def) => o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : def;

    static void JsonToDwg(string inPath, string outPath)
    {
        using var js = JsonDocument.Parse(File.ReadAllText(inPath));
        var root = js.RootElement;
        var ver = S(root, "version", "AC1027");
        var doc = new CadDocument();
        doc.Header.Version = Enum.Parse<ACadVersion>(ver);

        // 日本語の文字が化けないよう、標準の文字スタイルを TrueType の日本語フォントにする
        var std = doc.TextStyles[TextStyle.DefaultName];
        std.Filename = S(root, "font", "msgothic.ttc");

        int count = 0;
        foreach (var L in root.GetProperty("layers").EnumerateArray())
        {
            var name = S(L, "name", "0");
            Layer layer;
            if (doc.Layers.Contains(name)) layer = doc.Layers[name];
            else { layer = new Layer(name); doc.Layers.Add(layer); }
            if (L.TryGetProperty("aci", out var aci) && aci.ValueKind == JsonValueKind.Number) layer.Color = new Color((short)aci.GetInt32());

            foreach (var sh in L.GetProperty("shapes").EnumerateArray())
            {
                Entity e = null;
                switch (S(sh, "type", ""))
                {
                    case "polyline":
                    {
                        var pts = sh.GetProperty("pts");
                        bool closed = sh.TryGetProperty("closed", out var c) && c.ValueKind == JsonValueKind.True;
                        if (pts.GetArrayLength() == 2 && !closed) { e = new Line(P(pts[0]), P(pts[1])); break; }
                        if (pts.GetArrayLength() < 2) break;
                        var pl = new LwPolyline();
                        foreach (var p in pts.EnumerateArray()) pl.Vertices.Add(new LwPolyline.Vertex(new XY(p[0].GetDouble(), p[1].GetDouble())));
                        if (closed) pl.Flags |= LwPolylineFlags.Closed;
                        e = pl; break;
                    }
                    case "circle": e = new Circle { Center = P(sh.GetProperty("c")), Radius = D(sh.GetProperty("r")) }; break;
                    case "arc": e = new Arc { Center = P(sh.GetProperty("c")), Radius = D(sh.GetProperty("r")), StartAngle = D(sh.GetProperty("a0")), EndAngle = D(sh.GetProperty("a1")) }; break;
                    case "point": e = new Point(P(sh.GetProperty("p"))); break;
                    case "text":
                    {
                        var t = S(sh, "text", "");
                        if (t.Length == 0) break;
                        e = new TextEntity { Value = t, InsertPoint = P(sh.GetProperty("p")), Height = Math.Max(0.01, N(sh, "h", 1)), Rotation = N(sh, "rot", 0), Style = std };
                        break;
                    }
                }
                if (e == null) continue;
                e.Layer = layer;
                doc.Entities.Add(e);
                count++;
            }
        }
        using (var w = new DwgWriter(outPath, doc)) { w.Write(); }
        Console.WriteLine($"OK {count} entities -> {outPath} ({ver})");
    }

    static void Info(string path)
    {
        var doc = DwgReader.Read(path);
        Console.WriteLine("version: " + doc.Header.Version);
        foreach (var l in doc.Layers) Console.WriteLine($"layer: {l.Name} color={l.Color.Index}");
        foreach (var g in doc.Entities.GroupBy(x => x.GetType().Name)) Console.WriteLine($"entities: {g.Key} x{g.Count()}");
        foreach (var t in doc.Entities.OfType<TextEntity>().Take(20)) Console.WriteLine($"text: [{t.Layer?.Name}] {t.Value} @({t.InsertPoint.X:F3},{t.InsertPoint.Y:F3}) h={t.Height}");
    }
}
