using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace CustomItems.Editor;

/// <summary>
/// Parses Wavefront .obj files into native WPF MeshGeometry3D for real-time 3D preview.
/// </summary>
public static class ObjViewportHelper
{
    public static Model3DGroup? LoadObjModel(string filePath, string? tintHex)
    {
        if (!File.Exists(filePath)) return null;

        var positions = new List<Point3D>();
        var mesh = new MeshGeometry3D();

        foreach (var raw in File.ReadLines(filePath))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p[0] == "v" && p.Length >= 4)
            {
                positions.Add(new Point3D(ParseD(p[1]), ParseD(p[2]), ParseD(p[3])));
            }
            else if (p[0] == "f" && p.Length >= 4)
            {
                var idx = new int[p.Length - 1];
                for (int i = 1; i < p.Length; i++)
                {
                    var tok = p[i].Split('/')[0];
                    int v = int.TryParse(tok, out var n) ? (n > 0 ? n - 1 : positions.Count + n) : 0;
                    idx[i - 1] = Math.Clamp(v, 0, Math.Max(0, positions.Count - 1));
                }
                for (int i = 1; i < idx.Length - 1; i++)
                {
                    int baseIdx = mesh.Positions.Count;
                    mesh.Positions.Add(positions[idx[0]]);
                    mesh.Positions.Add(positions[idx[i]]);
                    mesh.Positions.Add(positions[idx[i + 1]]);
                    mesh.TriangleIndices.Add(baseIdx);
                    mesh.TriangleIndices.Add(baseIdx + 1);
                    mesh.TriangleIndices.Add(baseIdx + 2);
                }
            }
        }

        if (mesh.Positions.Count == 0) return null;

        // Normalize & center into a 2-unit bounding box
        var bounds = mesh.Bounds;
        double cx = bounds.X + bounds.SizeX / 2.0;
        double cy = bounds.Y + bounds.SizeY / 2.0;
        double cz = bounds.Z + bounds.SizeZ / 2.0;
        double maxSpan = Math.Max(Math.Max(bounds.SizeX, bounds.SizeY), Math.Max(bounds.SizeZ, 0.0001));
        double scale = 1.8 / maxSpan;

        var centered = new Point3DCollection(mesh.Positions.Count);
        foreach (var pt in mesh.Positions)
            centered.Add(new Point3D((pt.X - cx) * scale, (pt.Y - cy) * scale, (pt.Z - cz) * scale));
        mesh.Positions = centered;

        Color col = Color.FromRgb(212, 160, 74);
        if (!string.IsNullOrWhiteSpace(tintHex))
        {
            try { col = (Color)ColorConverter.ConvertFromString(tintHex); } catch { }
        }

        var mat = new DiffuseMaterial(new SolidColorBrush(col));
        var geom = new GeometryModel3D(mesh, mat) { BackMaterial = mat };

        var group = new Model3DGroup();
        group.Children.Add(geom);
        return group;
    }

    private static double ParseD(string s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0.0;
}
