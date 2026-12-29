using System.Globalization;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Rendering;

namespace CustomItems.Client.Services;

/// <summary>
/// Lightweight runtime Wavefront .OBJ parser + EFT Unity 6 PBR Material builder.
/// Runs cleanly under IL2CPP without external native dependencies.
/// </summary>
public static class ObjMeshLoader
{
    public static Mesh? LoadObjFile(string filePath, ManualLogSource log)
    {
        try
        {
            if (!File.Exists(filePath)) return null;

            var positions = new List<Vector3>(256);
            var uvs = new List<Vector2>(256);
            var normals = new List<Vector3>(256);

            var outVerts = new List<Vector3>(512);
            var outUvs = new List<Vector2>(512);
            var outNormals = new List<Vector3>(512);
            var outTris = new List<int>(1024);
            var vertCache = new Dictionary<(int v, int vt, int vn), int>();

            foreach (var rawLine in File.ReadLines(filePath))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line[0] == '#') continue;

                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;

                switch (parts[0])
                {
                    case "v" when parts.Length >= 4:
                        positions.Add(new Vector3(ParseF(parts[1]), ParseF(parts[2]), ParseF(parts[3])));
                        break;
                    case "vt" when parts.Length >= 3:
                        uvs.Add(new Vector2(ParseF(parts[1]), ParseF(parts[2])));
                        break;
                    case "vn" when parts.Length >= 4:
                        normals.Add(new Vector3(ParseF(parts[1]), ParseF(parts[2]), ParseF(parts[3])));
                        break;
                    case "f" when parts.Length >= 4:
                        var faceIndices = new int[parts.Length - 1];
                        for (int i = 1; i < parts.Length; i++)
                        {
                            var key = ParseFaceToken(parts[i], positions.Count, uvs.Count, normals.Count);
                            if (!vertCache.TryGetValue(key, out int idx))
                            {
                                idx = outVerts.Count;
                                vertCache[key] = idx;
                                outVerts.Add(key.v >= 0 && key.v < positions.Count ? positions[key.v] : Vector3.zero);
                                outUvs.Add(key.vt >= 0 && key.vt < uvs.Count ? uvs[key.vt] : Vector2.zero);
                                outNormals.Add(key.vn >= 0 && key.vn < normals.Count ? normals[key.vn] : Vector3.up);
                            }
                            faceIndices[i - 1] = idx;
                        }
                        for (int i = 1; i < faceIndices.Length - 1; i++)
                        {
                            outTris.Add(faceIndices[0]);
                            outTris.Add(faceIndices[i]);
                            outTris.Add(faceIndices[i + 1]);
                        }
                        break;
                }
            }

            if (outVerts.Count == 0 || outTris.Count == 0)
            {
                log.LogWarning($"[CustomItems] OBJ 文件无有效几何体: {filePath}");
                return null;
            }

            var mesh = new Mesh
            {
                name = Path.GetFileNameWithoutExtension(filePath),
                hideFlags = HideFlags.DontUnloadUnusedAsset
            };
            if (outVerts.Count > 65535)
                mesh.indexFormat = IndexFormat.UInt32;

            mesh.SetVertices(outVerts.ToArray());
            mesh.SetTriangles(outTris.ToArray(), 0);
            mesh.SetUVs(0, outUvs.ToArray());

            if (normals.Count > 0)
                mesh.SetNormals(outNormals.ToArray());
            else
                mesh.RecalculateNormals();

            mesh.RecalculateBounds();
            return mesh;
        }
        catch (Exception ex)
        {
            log.LogError($"[CustomItems] 解析 OBJ 失败 ({filePath}): {ex.Message}");
            return null;
        }
    }

    public static Material? CreateSafeEftMaterial(Texture2D? albedo, string? tintHex, Shader? fallbackShader, ManualLogSource log)
    {
        Shader? shader =
            Shader.Find("p0/Reflective/Bumped Specular SMap") ??
            Shader.Find("Standard") ??
            Shader.Find("Universal Render Pipeline/Lit") ??
            fallbackShader ??
            Shader.Find("Sprites/Default") ??
            Shader.Find("Hidden/Internal-Colored");

        if (shader == null)
        {
            log.LogError("[CustomItems] 找不到任何可用的 Unity Shader，跳过 OBJ 材质创建以防止崩溃。");
            return null;
        }

        var mat = new Material(shader)
        {
            hideFlags = HideFlags.DontUnloadUnusedAsset
        };

        if (albedo != null)
            mat.mainTexture = albedo;

        if (!string.IsNullOrWhiteSpace(tintHex) && ColorUtility.TryParseHtmlString(tintHex, out var color))
            mat.color = color;
        else
            mat.color = Color.white;

        return mat;
    }

    private static float ParseF(string s) =>
        float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : 0f;

    private static (int v, int vt, int vn) ParseFaceToken(string tok, int vCount, int vtCount, int vnCount)
    {
        var segs = tok.Split('/');
        int v = segs.Length > 0 ? ResolveIndex(segs[0], vCount) : -1;
        int vt = segs.Length > 1 ? ResolveIndex(segs[1], vtCount) : -1;
        int vn = segs.Length > 2 ? ResolveIndex(segs[2], vnCount) : -1;
        return (v, vt, vn);
    }

    private static int ResolveIndex(string s, int count)
    {
        if (!int.TryParse(s, out int idx) || idx == 0) return -1;
        return idx > 0 ? idx - 1 : count + idx;
    }
}
