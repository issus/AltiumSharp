using System.Numerics;
using System.Text.Json.Nodes;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Rendering.Gltf.Geometry;
using OriginalCircuit.Mech.GLTF;
using OriginalCircuit.Mech.GLTF.Step;
using OriginalCircuit.Mech.STEP.Geometry;
using OriginalCircuit.Mech.STEP.Schema;
using OriginalCircuit.Mech.STEP.Tessellation;
using OriginalCircuit.Mech.STEP.Topology;
using Vec2 = OriginalCircuit.Altium.Rendering.Gltf.Geometry.Vec2;

namespace OriginalCircuit.Altium.Rendering.Gltf;

/// <summary>
/// Places each component's embedded 3D STEP body onto the board. The model is parsed and tessellated
/// once per unique model id (cached, with its per-face STEP colours preserved), then each placement
/// is transformed into board space — the model's canonical orientation (PcbModel rotation/Dz), the
/// body's 3D rotation, the footprint 2D rotation, the board XY location and the model's Dz — and
/// emitted as its own toggleable node under a single "Components" node. Bottom-side bodies are
/// turned over under the board.
/// </summary>
internal sealed class GltfComponentPlacer(
    PcbDocument doc,
    GltfRenderSettings settings,
    PcbStackup stack,
    GltfBuilder builder,
    double centerXMm,
    double centerYMm)
{
    // The STEP tessellator's fallback colour when a face carries no STEP colour style.
    private static readonly Rgba DefaultColor = new(0.75, 0.75, 0.78);

    private readonly Dictionary<string, CanonicalMesh?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _materials = [];
    private readonly PbrMaterialPolicy _policy = PbrMaterialPolicy.Default;

    // One run of triangles sharing a STEP material within a model's canonical mesh.
    private sealed record CanonicalGroup(Rgba Color, string? Name, List<int> Indices);

    private sealed record CanonicalMesh(List<Vector3> Positions, List<Vector3> Normals, List<CanonicalGroup> Groups);

    /// <summary>Places all component bodies and returns a single "Components" group node, or null if none.</summary>
    public int? Build()
    {
        var children = new List<int>();
        foreach (var (mesh, name, extras) in BuildMeshes())
            children.Add(builder.AddNode(mesh: mesh, name: name, extras: extras));
        return children.Count > 0 ? builder.AddNode(name: "Components", children: children) : null;
    }

    /// <summary>
    /// Builds the (shared) mesh for each component body and returns it as a (mesh, name, extras) descriptor
    /// without wrapping it in a node — so a panel can instance the whole sub-board at many array positions
    /// while every STEP model is tessellated only once.
    /// </summary>
    public List<(int Mesh, string Name, JsonObject Extras)> BuildMeshes()
    {
        var result = new List<(int, string, JsonObject)>();

        var models = new Dictionary<string, PcbModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in doc.Models)
            if (!string.IsNullOrEmpty(m.Id)) models[m.Id] = m;

        double boardTopZ = stack.ForLayer(37)?.Z1Mm ?? stack.TotalThicknessMm;
        double boardBottomZ = stack.ForLayer(38)?.Z0Mm ?? 0;

        foreach (var body in doc.ComponentBodies.OfType<PcbComponentBody>())
        {
            // An extruded body: MODELTYPE 0, or a body with no model at all (as built in code; it reads back as 0).
            if (body.ModelType == ExtrudedModelType || string.IsNullOrEmpty(body.ModelId))
            {
                if (EmitExtrudedBody(body, boardTopZ, boardBottomZ) is { } extruded)
                    result.Add(extruded);
                continue;
            }
            if (string.IsNullOrEmpty(body.ModelId) || !models.TryGetValue(body.ModelId, out var model)) continue;
            if (string.IsNullOrWhiteSpace(model.StepData)) continue;

            CanonicalMesh? canonical = GetCanonical(body.ModelId, model);
            if (canonical is null || canonical.Groups.Count == 0) continue;

            if (EmitBody(body, canonical, boardTopZ, boardBottomZ) is { } descriptor)
                result.Add(descriptor);
        }

        return result;
    }

    private (int Mesh, string Name, JsonObject Extras)? EmitBody(PcbComponentBody body, CanonicalMesh canonical, double boardTopZ, double boardBottomZ)
    {
        bool bottom = IsBottomSide(body);

        // Footprint + 3D placement rotations (degrees), applied after the model's canonical pose.
        // A bottom-side part is turned by its 3D rotation, then over about the X axis (y and z negated),
        // then by its 2D rotation, which is counter-clockwise from the top on either side: once the part
        // is turned over, that is the 3D angle less the 2D one. Mirroring z alone gives the part's mirror
        // image, with pegs and pin 1 on the wrong side.
        double rx = body.Model3DRotX, ry = body.Model3DRotY;
        double rz = bottom ? body.Model3DRotZ - body.Model2DRotation : body.Model3DRotZ + body.Model2DRotation;
        double tx = body.Model2DLocation.X.ToMm() - centerXMm;
        double ty = body.Model2DLocation.Y.ToMm() - centerYMm;
        // Altium seats an embedded model by its Dz and rotations alone, with z=0 at the board face. The
        // body's StandoffHeight records the model's clearance off the board, taken from the model, and
        // does not move it.
        double standoff = body.Model3DDz.ToMm();

        var positions = new List<Vector3>(canonical.Positions.Count);
        var normals = new List<Vector3>(canonical.Normals.Count);
        foreach (var p in canonical.Positions)
        {
            var (x, y, z) = Rotate(p.X, p.Y, p.Z, rx, ry, rz);
            // A bottom-side part is turned over under the board and hangs below the bottom face.
            if (bottom) y = -y;
            double wz = bottom ? boardBottomZ - standoff - z : boardTopZ + standoff + z;
            positions.Add(new Vector3((float)(x + tx), (float)(y + ty), (float)wz));
        }
        foreach (var n in canonical.Normals)
        {
            var (x, y, z) = Rotate(n.X, n.Y, n.Z, rx, ry, rz);
            if (bottom) { y = -y; z = -z; }   // turned over with the part
            var v = new Vector3((float)x, (float)y, (float)z);
            normals.Add(v.LengthSquared() > 1e-12f ? Vector3.Normalize(v) : new Vector3(0, 0, 1));
        }

        var indices = new List<int>();
        var parts = new List<MeshPartSpec>();
        foreach (var g in canonical.Groups)
        {
            if (g.Indices.Count == 0) continue;
            int offset = indices.Count;
            indices.AddRange(g.Indices);   // turning over is a rotation, so the winding is kept
            parts.Add(new MeshPartSpec(offset, g.Indices.Count, MaterialFor(g.Color, g.Name)));
        }
        if (parts.Count == 0) return null;

        string name = ComponentName(body);
        int mesh = builder.AddMesh(positions, normals, indices, parts, name);

        var extras = new JsonObject { ["role"] = "component", ["group"] = "Components", ["designator"] = name, ["side"] = bottom ? "bottom" : "top" };
        if (!string.IsNullOrEmpty(body.ModelName)) extras["model"] = body.ModelName;
        return (mesh, name, extras);
    }

    // MODEL.MODELTYPE 0: a body drawn as its outline extruded between two heights, with no model file.
    private const int ExtrudedModelType = 0;

    /// <summary>
    /// An extruded body: its outline as a prism from <see cref="PcbComponentBody.StandoffHeight"/> to
    /// <see cref="PcbComponentBody.OverallHeight"/> off the board face (below the bottom face for a
    /// bottom-side part), in the body's colour and opacity.
    /// </summary>
    private (int Mesh, string Name, JsonObject Extras)? EmitExtrudedBody(PcbComponentBody body, double boardTopZ, double boardBottomZ)
    {
        var ring = body.Outline.Select(p => new Vec2(p.X.ToMm() - centerXMm, p.Y.ToMm() - centerYMm)).ToList();
        if (ring.Count >= 2 && ring[0] == ring[^1]) ring.RemoveAt(ring.Count - 1);
        if (ring.Count < 3) return null;
        double area = 0;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++) area += (ring[j].X - ring[i].X) * (ring[j].Y + ring[i].Y);
        if (Math.Abs(area) < 1e-12) return null;
        if (area > 0) ring.Reverse();                                   // counter-clockwise

        double low = body.StandoffHeight.ToMm(), high = body.OverallHeight.ToMm();
        if (high < low) (low, high) = (high, low);
        if (high - low < 1e-6) return null;
        bool bottom = IsBottomSide(body);
        double z0 = bottom ? boardBottomZ - high : boardTopZ + low;
        double z1 = bottom ? boardBottomZ - low : boardTopZ + high;

        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var indices = new List<int>();
        var cap = Triangulator.Triangulate(ring);
        void Cap(double z, bool up)
        {
            int start = positions.Count;
            foreach (var p in ring) { positions.Add(new Vector3((float)p.X, (float)p.Y, (float)z)); normals.Add(new Vector3(0, 0, up ? 1 : -1)); }
            for (int t = 0; t + 2 < cap.Count; t += 3)
            {
                indices.Add(start + cap[t]);
                if (up) { indices.Add(start + cap[t + 1]); indices.Add(start + cap[t + 2]); }
                else { indices.Add(start + cap[t + 2]); indices.Add(start + cap[t + 1]); }
            }
        }
        Cap(z1, up: true);
        Cap(z0, up: false);
        for (int i = 0; i < ring.Count; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Count];
            var outward = Vector3.Normalize(new Vector3((float)(b.Y - a.Y), (float)(a.X - b.X), 0));
            if (float.IsNaN(outward.X)) continue;
            int start = positions.Count;
            positions.Add(new Vector3((float)a.X, (float)a.Y, (float)z0));
            positions.Add(new Vector3((float)b.X, (float)b.Y, (float)z0));
            positions.Add(new Vector3((float)b.X, (float)b.Y, (float)z1));
            positions.Add(new Vector3((float)a.X, (float)a.Y, (float)z1));
            for (int k = 0; k < 4; k++) normals.Add(outward);
            indices.AddRange([start, start + 1, start + 2, start, start + 2, start + 3]);
        }

        // Altium colours are Delphi TColor values: 0x00BBGGRR.
        int c = body.BodyColor3D;
        var color = new Rgba((c & 0xFF) / 255.0, ((c >> 8) & 0xFF) / 255.0, ((c >> 16) & 0xFF) / 255.0,
            Math.Clamp(body.BodyOpacity3D, 0, 1));
        string name = ComponentName(body);
        int mesh = builder.AddMesh(positions, normals, indices, [new MeshPartSpec(0, indices.Count, MaterialFor(color, null))], name);
        var extras = new JsonObject { ["role"] = "component", ["group"] = "Components", ["designator"] = name, ["side"] = bottom ? "bottom" : "top", ["extruded"] = true };
        return (mesh, name, extras);
    }

    private int MaterialFor(Rgba color, string? name)
    {
        string key = $"{color.R:F4},{color.G:F4},{color.B:F4},{color.A:F4}|{name}";
        if (_materials.TryGetValue(key, out int idx)) return idx;
        idx = builder.AddMaterial(_policy.ToMaterialSpec(color, name, doubleSided: true));
        _materials[key] = idx;
        return idx;
    }

    // Tessellates the model once and bakes its canonical orientation (PcbModel rotation + Dz),
    // grouping triangles by their STEP per-face material colour.
    private CanonicalMesh? GetCanonical(string modelId, PcbModel model)
    {
        if (_cache.TryGetValue(modelId, out var cached)) return cached;

        CanonicalMesh? result = null;
        try
        {
            var stepModel = StepModel.Parse(model.StepData);
            double mm = StepLengthUnit.MillimetresPerUnit(stepModel);
            // The tessellator takes its grid on B-spline faces from the tolerance as if that were in mm, and a fine grid
            // costs minutes. So a model in a larger unit keeps the number, and gets its round edges by their segments.
            var options = new TessellationOptions
            {
                ChordTolerance = settings.ComponentChordToleranceMm / Math.Min(mm, 1),
                MinCurveSegments = mm > 1 ? 24 : TessellationOptions.Default.MinCurveSegments,
            };
            var tess = new Tessellator(stepModel, options);

            var positions = new List<Vector3>();
            var normals = new List<Vector3>();
            var groups = new Dictionary<string, CanonicalGroup>();

            // The cached mesh is the raw tessellated STEP geometry (in the model's native frame, in mm). The
            // body's Model3DRot — applied per placement in EmitBody — is the absolute orientation and
            // already includes any axis correction, so PcbModel.RotationX/Y/Z/Dz (the model's stored
            // default) must NOT be applied here too, or rotated parts get double-rotated onto their side.
            foreach (var (transform, tri) in CollectMeshes(tess, stepModel))
            {
                int baseIndex = positions.Count;
                for (int i = 0; i < tri.Positions.Count; i++)
                {
                    Vec3 wp = transform.TransformPoint(tri.Positions[i]);
                    positions.Add(new Vector3((float)(wp.X * mm), (float)(wp.Y * mm), (float)(wp.Z * mm)));

                    Vec3 wn = i < tri.Normals.Count ? transform.TransformDirection(tri.Normals[i]) : new Vec3(0, 0, 1);
                    var nv = new Vector3((float)wn.X, (float)wn.Y, (float)wn.Z);
                    normals.Add(nv.LengthSquared() > 1e-12f ? Vector3.Normalize(nv) : new Vector3(0, 0, 1));
                }

                foreach (var part in tri.Parts)
                {
                    Rgba color = part.Material?.Color ?? DefaultColor;
                    string? matName = part.Material?.Name;
                    string key = $"{color.R:F4},{color.G:F4},{color.B:F4},{color.A:F4}|{matName}";
                    if (!groups.TryGetValue(key, out var group))
                    {
                        group = new CanonicalGroup(color, matName, []);
                        groups[key] = group;
                    }
                    int end = part.IndexOffset + part.IndexCount;
                    for (int k = part.IndexOffset; k < end; k++)
                        group.Indices.Add(baseIndex + tri.Indices[k]);
                }
            }

            var groupList = groups.Values.Where(g => g.Indices.Count > 0).ToList();
            if (groupList.Count > 0) result = new CanonicalMesh(positions, normals, groupList);
        }
        catch
        {
            // A model that cannot be parsed/tessellated is skipped rather than failing the render.
            result = null;
        }

        _cache[modelId] = result;
        return result;
    }

    private static List<(Matrix4 Transform, TriangleMesh Mesh)> CollectMeshes(Tessellator tess, StepModel model)
    {
        var found = new List<(Matrix4, TriangleMesh)>();
        foreach (var item in Flatten(tess.TessellateScene(), Matrix4.Identity)) found.Add(item);
        if (found.Count > 0) return found;

        // Fallback: a model with no assembly occurrences — tessellate its representations directly.
        foreach (var rep in model.OfType<Representation>())
        {
            var mesh = tess.TessellateRepresentation(rep);
            if (mesh is not null) found.Add((Matrix4.Identity, mesh));
        }
        return found;
    }

    private static IEnumerable<(Matrix4 Transform, TriangleMesh Mesh)> Flatten(SceneNode node, Matrix4 parent)
    {
        Matrix4 world = parent * node.Transform;
        if (node.Mesh is { } mesh) yield return (world, mesh);
        foreach (var child in node.Children)
            foreach (var item in Flatten(child, world))
                yield return item;
    }

    // A component body is on the bottom side when its parent component sits on the bottom copper
    // layer (32), or when the body's own mechanical placement layer is a bottom layer.
    private bool IsBottomSide(PcbComponentBody body)
    {
        if (body.ComponentIndex < 0 || body.ComponentIndex >= doc.Components.Count) return false;
        var comp = doc.Components[body.ComponentIndex];
        if (comp.Layer == 32) return true;                       // placed on the Bottom layer
        return comp is PcbComponent pc && pc.FlippedOnLayer;     // mirrored to the bottom side
    }

    private string ComponentName(PcbComponentBody body)
    {
        if (body.ComponentIndex >= 0 && body.ComponentIndex < doc.Components.Count)
        {
            var component = doc.Components[body.ComponentIndex];
            string? designator = (component as PcbComponent)?.Designator ?? component.Name;
            if (!string.IsNullOrEmpty(designator)) return designator;
        }
        if (!string.IsNullOrEmpty(body.Name)) return body.Name!;
        return body.ModelName ?? "Component";
    }

    private static (double X, double Y, double Z) Rotate(double x, double y, double z, double degX, double degY, double degZ)
    {
        if (degX != 0) { double a = degX * Math.PI / 180.0, c = Math.Cos(a), s = Math.Sin(a); (y, z) = ((y * c) - (z * s), (y * s) + (z * c)); }
        if (degY != 0) { double a = degY * Math.PI / 180.0, c = Math.Cos(a), s = Math.Sin(a); (x, z) = ((x * c) + (z * s), (-x * s) + (z * c)); }
        if (degZ != 0) { double a = degZ * Math.PI / 180.0, c = Math.Cos(a), s = Math.Sin(a); (x, y) = ((x * c) - (y * s), (x * s) + (y * c)); }
        return (x, y, z);
    }
}
