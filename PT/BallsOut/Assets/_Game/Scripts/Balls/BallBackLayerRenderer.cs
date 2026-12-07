using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace BallsOut
{
    /// <summary>
    /// Ported from Marble Drop's tank: every ball resting in the pile draws two darker "fake" twins
    /// tucked into the lattice gaps behind it (a mid-back and a deep-back layer), so the pile reads
    /// as a deep, crowded heap while gameplay stays a single readable layer. Twins are GPU-instanced,
    /// have no state of their own and follow their ball's visual every frame.
    /// Needs the "Balls Out/Jelly Marble" shader on the ball material: the front ball writes stencil
    /// bit 0, the mid layer only shades where bit 0 is clear and writes bit 1, the deep layer only
    /// where both are clear, so twins never overdraw the balls in front of them.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BallBackLayerRenderer : MonoBehaviour
    {
        private const int InstanceChunk = 250; // fits a 16 KB GLES3 UBO
        private const float MidShade = 0.58f;
        private const float DeepShade = 0.24f;
        private static readonly int DepthShadeId = Shader.PropertyToID("_DepthShade");
        private static readonly int ArtTintId = Shader.PropertyToID("_ArtTint");
        private static readonly int HazeColorId = Shader.PropertyToID("_HazeColor");
        private static readonly Dictionary<Material, Material[]> TwinMaterials = new Dictionary<Material, Material[]>();

        [Tooltip("Draw the mid-back (lighter dark) twin layer.")]
        public bool midLayer = true;
        [Tooltip("Draw the darkest deep-back twin layer.")]
        public bool deepLayer = true;
        [Tooltip("Twin depth below its ball, in ball radii (mid, deep).")]
        public Vector2 depthRadii = new Vector2(0.55f, 1.1f);
        [Tooltip("Twin size relative to its ball (mid, deep).")]
        public Vector2 sizeScale = new Vector2(1.02f, 1.06f);

        private BallBoxLevelRuntime runtime;
        private readonly Dictionary<Material, Batch> batches = new Dictionary<Material, Batch>();
        private readonly Matrix4x4[] chunkMatrices = new Matrix4x4[InstanceChunk];
        private readonly List<float> chunkShades = new List<float>(InstanceChunk);
        private readonly List<Vector4> chunkTints = new List<Vector4>(InstanceChunk);
        private MaterialPropertyBlock block;

        private sealed class Batch
        {
            public Mesh mesh;
            public Material mid, deep;
            public readonly List<Matrix4x4> midMatrices = new List<Matrix4x4>();
            public readonly List<float> midShades = new List<float>();
            public readonly List<Matrix4x4> deepMatrices = new List<Matrix4x4>();
            public readonly List<float> deepShades = new List<float>();
        }

        // Off in Balls Out: the fake twins did not suit this game's look. Set true to bring them back.
        private const bool AutoAttach = false;

        // BallBoxLevelRuntime resets its static event at SubsystemRegistration, before this runs.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Hook()
        {
            TwinMaterials.Clear();
            BallBoxLevelRuntime.OnRuntimeLoaded -= Attach;
#pragma warning disable CS0162
            if (AutoAttach) BallBoxLevelRuntime.OnRuntimeLoaded += Attach;
#pragma warning restore CS0162
        }

        private static void Attach(BallBoxLevelRuntime loaded)
        {
            if (loaded == null) return;
            var layer = loaded.GetComponent<BallBackLayerRenderer>();
            if (layer == null) layer = loaded.gameObject.AddComponent<BallBackLayerRenderer>();
            layer.runtime = loaded;
        }

        private void Awake()
        {
            if (runtime == null) runtime = GetComponent<BallBoxLevelRuntime>();
            block = new MaterialPropertyBlock();
        }

        private void LateUpdate()
        {
            if ((!midLayer && !deepLayer) || runtime == null) return;
            BallMicroGrid grid = runtime.Balls;
            if (grid == null || grid.Board == null || grid.Board.Root == null) return;
            Transform root = grid.Board.Root;

            foreach (Batch b in batches.Values)
            {
                b.midMatrices.Clear(); b.midShades.Clear();
                b.deepMatrices.Clear(); b.deepShades.Clear();
            }

            float cell = grid.Board.CellSize;
            float minX = BallMicroGrid.WallClearance * cell;
            float maxX = (grid.Board.Width - BallMicroGrid.WallClearance) * cell;
            Matrix4x4 toWorld = root.localToWorldMatrix;
            // Twins sink along the camera's view ray, so on the tilted camera they stay tucked
            // right behind their ball on screen instead of sliding out under the pile.
            Camera cam = Camera.main;
            Vector3 view = cam != null ? root.InverseTransformDirection(cam.transform.forward) : Vector3.down;
            float sinkZ = view.y < -0.05f ? view.z / -view.y : 0f;
            int width = grid.Width, height = grid.Height;
            int firstRow = grid.Board.Definition.lowerGridHeight * LevelDefinition.MicroResolution;

            for (int y = firstRow; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    var c = new Vector2Int(x, y);
                    BallState ball = grid.Get(c);
                    if (ball == null) continue;
                    Transform visual = ball.Visual;
                    if (visual == null || visual.parent != root || !visual.gameObject.activeSelf) continue;
                    Batch batch = GetBatch(ball.Color, visual);
                    if (batch == null) continue;

                    Vector3 p = visual.localPosition;
                    float d = visual.localScale.x;
                    float r = d * 0.5f;
                    uint h = (uint)RuntimeHelpers.GetHashCode(ball) * 2654435761u;

                    // A twin only goes where a ball in front can hide it, so none shows as a ghost ball
                    // on the open top of the pile or beside an empty site.
                    int odd = y & 1;
                    bool upLeft = grid.Get(new Vector2Int(x + odd - 1, y + 1)) != null;
                    bool upRight = grid.Get(new Vector2Int(x + odd, y + 1)) != null;
                    bool hasLeft = grid.Get(new Vector2Int(x - 1, y)) != null;
                    bool hasRight = grid.Get(new Vector2Int(x + 1, y)) != null;
                    float zSign = upLeft || upRight ? 1f : -1f;

                    if (midLayer)
                    {
                        float side = Rand(ref h) < 0.5f ? -1f : 1f;
                        float midZ = -1f;
                        // Up-and-sideways gap: needs the upper neighbour on that side.
                        if (side < 0f ? upLeft : upRight) midZ = 1f;
                        else if (side < 0f ? upRight : upLeft) { side = -side; midZ = 1f; }
                        else side = SafeSide(side, hasLeft, hasRight);
                        float ox = (0.85f + (Rand(ref h) - 0.5f) * 0.16f) * side;
                        float oz = (0.82f + (Rand(ref h) - 0.5f) * 0.24f) * midZ;
                        float sink = depthRadii.x * r;
                        float mx = Mathf.Clamp(p.x + ox * r, minX + r, maxX - r);
                        float s = d * sizeScale.x;
                        batch.midMatrices.Add(toWorld * Matrix4x4.TRS(new Vector3(mx, p.y - sink, p.z + oz * r + sink * sinkZ),
                            Quaternion.identity, new Vector3(s, s, s)));
                        batch.midShades.Add(MidShade + (Rand(ref h) - 0.5f) * 0.08f);
                    }
                    if (deepLayer)
                    {
                        float side = SafeSide(-1f, hasLeft, hasRight);
                        float ox = (0.88f + (Rand(ref h) - 0.5f) * 0.52f) * side;
                        float oz = (0.16f + (Rand(ref h) - 0.5f) * 0.64f) * zSign;
                        float sink = depthRadii.y * r;
                        float dx = p.x + ox * r;
                        if (dx < minX + r || dx > maxX - r) dx = p.x - ox * r;
                        float s = d * sizeScale.y;
                        batch.deepMatrices.Add(toWorld * Matrix4x4.TRS(new Vector3(Mathf.Clamp(dx, minX + r, maxX - r),
                            p.y - sink, p.z + oz * r + sink * sinkZ), Quaternion.identity, new Vector3(s, s, s)));
                        batch.deepShades.Add(DeepShade + (Rand(ref h) - 0.5f) * 0.12f);
                    }
                }

            int layer = root.gameObject.layer;
            foreach (Batch b in batches.Values)
            {
                Draw(b.mesh, b.mid, b.midMatrices, b.midShades, layer);
                Draw(b.mesh, b.deep, b.deepMatrices, b.deepShades, layer);
            }
        }

        private Batch GetBatch(BallColorDefinition color, Transform visual)
        {
            Material front = color != null ? color.ballMaterial : null;
            if (front == null || !front.HasProperty(DepthShadeId)) return null;
            if (batches.TryGetValue(front, out Batch batch)) return batch;
            var filter = visual.GetComponentInChildren<MeshFilter>(true);
            if (filter == null || filter.sharedMesh == null) return null;
            Material[] twins = GetTwinMaterials(front);
            batch = new Batch { mesh = filter.sharedMesh, mid = twins[0], deep = twins[1] };
            batches.Add(front, batch);
            return batch;
        }

        private void Draw(Mesh mesh, Material material, List<Matrix4x4> matrices, List<float> shades, int layer)
        {
            int count = matrices.Count;
            for (int start = 0; start < count; start += InstanceChunk)
            {
                int n = Mathf.Min(InstanceChunk, count - start);
                matrices.CopyTo(start, chunkMatrices, 0, n);
                chunkShades.Clear();
                chunkTints.Clear();
                for (int k = 0; k < n; k++)
                {
                    chunkShades.Add(shades[start + k]);
                    chunkTints.Add(Vector4.zero);
                }
                block.Clear();
                block.SetFloatArray(DepthShadeId, chunkShades);
                block.SetVectorArray(ArtTintId, chunkTints);
                Graphics.DrawMeshInstanced(mesh, 0, material, chunkMatrices, n, block, ShadowCastingMode.Off, false, layer);
            }
        }

        // Keeps the preferred side when a ball sits there (or neither side has one, e.g. a wall).
        private static float SafeSide(float side, bool hasLeft, bool hasRight)
        {
            if (side < 0f && !hasLeft && hasRight) return 1f;
            if (side > 0f && !hasRight && hasLeft) return -1f;
            return side;
        }

        // xorshift on a per-ball seed: each ball keeps the same twin layout for its whole life.
        private static float Rand(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state & 0xFFFFFF) / 16777216f;
        }

        /// <summary>Mid-back and deep-back copies of a front Jelly Marble material (Marble Drop's stencil setup).</summary>
        public static Material[] GetTwinMaterials(Material front)
        {
            if (TwinMaterials.TryGetValue(front, out Material[] cached) && cached[0] != null && cached[1] != null)
                return cached;
            var mid = new Material(front) { name = front.name + "_MidBack", enableInstancing = true, hideFlags = HideFlags.DontSave };
            mid.SetFloat("_ZWrite", 0f);
            mid.SetFloat("_StencilRef", 2f);
            mid.SetFloat("_StencilReadMask", 1f);
            mid.SetFloat("_StencilWriteMask", 2f);
            mid.SetFloat("_StencilComp", (float)CompareFunction.Equal);
            mid.SetFloat("_StencilPass", (float)StencilOp.Replace);
            mid.renderQueue = front.renderQueue + 1;

            var deep = new Material(front) { name = front.name + "_DeepBack", enableInstancing = true, hideFlags = HideFlags.DontSave };
            deep.SetFloat("_ZWrite", 0f);
            deep.SetFloat("_StencilRef", 0f);
            deep.SetFloat("_StencilReadMask", 3f);
            deep.SetFloat("_StencilWriteMask", 0f);
            deep.SetFloat("_StencilComp", (float)CompareFunction.Equal);
            deep.SetFloat("_StencilPass", (float)StencilOp.Keep);
            deep.renderQueue = front.renderQueue + 2;

            cached = new[] { mid, deep };
            TwinMaterials[front] = cached;
            return cached;
        }
    }
}
