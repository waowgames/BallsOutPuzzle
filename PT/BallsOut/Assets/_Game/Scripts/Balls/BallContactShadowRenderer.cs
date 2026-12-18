using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BallsOut
{
    /// <summary>
    /// Soft round contact shadow on the depot floor under every ball in the pile, offset away from
    /// the Jelly Marble key light. The balls hide most of each blob; the fringes overlap in the gaps
    /// between balls and darken them like ambient occlusion, which seats the pile on the floor.
    /// GPU-instanced, stateless, follows each ball's visual every frame.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BallContactShadowRenderer : MonoBehaviour
    {
        public const string MaterialResource = "BallContactShadow";
        private const int InstanceChunk = 500;

        [Tooltip("Blob diameter relative to the ball.")]
        public float size = 2.0f;
        [Tooltip("Shift away from the key light, in ball radii (x right, y up the board).")]
        public Vector2 offset = new Vector2(0.15f, -0.3f);
        [Tooltip("Lift above the depot floor, in local units, to avoid z-fighting.")]
        public float floorLift = 0.004f;

        private static readonly int PileFloorYId = Shader.PropertyToID("_BallPileFloorY");
        private static readonly int PileRadiusId = Shader.PropertyToID("_BallPileRadius");
        private static readonly int PileRectId = Shader.PropertyToID("_BallPileRect");
        private static Material material;
        private static Mesh quad;
        private BallBoxLevelRuntime runtime;
        private readonly List<Matrix4x4> matrices = new List<Matrix4x4>();
        private readonly Matrix4x4[] chunk = new Matrix4x4[InstanceChunk];

        // BallBoxLevelRuntime resets its static event at SubsystemRegistration, before this runs.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Hook()
        {
            BallBoxLevelRuntime.OnRuntimeLoaded -= Attach;
            BallBoxLevelRuntime.OnRuntimeLoaded += Attach;
        }

        private static void Attach(BallBoxLevelRuntime loaded)
        {
            if (loaded == null) return;
            var shadows = loaded.GetComponent<BallContactShadowRenderer>();
            if (shadows == null) shadows = loaded.gameObject.AddComponent<BallContactShadowRenderer>();
            shadows.runtime = loaded;
        }

        private void Awake()
        {
            if (runtime == null) runtime = GetComponent<BallBoxLevelRuntime>();
            if (material == null) material = Resources.Load<Material>(MaterialResource);
            if (quad == null) quad = CreateQuad();
        }

        private void LateUpdate()
        {
            if (material == null || runtime == null) return;
            BallMicroGrid grid = runtime.Balls;
            if (grid == null || grid.Board == null || grid.Board.Root == null) return;
            Transform root = grid.Board.Root;
            Matrix4x4 toWorld = root.localToWorldMatrix;
            float floorY = grid.Board.Definition.DepotFloorHeight + floorLift;
            int firstRow = grid.Board.Definition.LowestBallRow;

            matrices.Clear();
            float worldRadius = 0f;
            for (int y = firstRow; y < grid.Height; y++)
                for (int x = 0; x < grid.Width; x++)
                {
                    BallState ball = grid.Get(new Vector2Int(x, y));
                    Transform visual = ball != null ? ball.Visual : null;
                    if (visual == null || visual.parent != root || !visual.gameObject.activeSelf) continue;
                    Vector3 p = visual.localPosition;
                    float d = visual.localScale.x;
                    float r = d * 0.5f;
                    float s = d * size;
                    if (worldRadius <= 0f) worldRadius = r * root.lossyScale.y;
                    matrices.Add(toWorld * Matrix4x4.TRS(new Vector3(p.x + offset.x * r, floorY, p.z + offset.y * r),
                        Quaternion.identity, new Vector3(s, 1f, s)));
                }

            PublishPile(grid, root, worldRadius);

            int layer = root.gameObject.layer;
            for (int start = 0; start < matrices.Count; start += InstanceChunk)
            {
                int n = Mathf.Min(InstanceChunk, matrices.Count - start);
                matrices.CopyTo(start, chunk, 0, n);
                Graphics.DrawMeshInstanced(quad, 0, material, chunk, n, null, ShadowCastingMode.Off, false, layer);
            }
        }

        // Feeds the Jelly Marble shader's height occlusion (_PileAO): floor, ball size, depot area.
        private static void PublishPile(BallMicroGrid grid, Transform root, float worldRadius)
        {
            LevelDefinition level = grid.Board.Definition;
            float cell = grid.Board.CellSize;
            Vector3 a = root.TransformPoint(new Vector3(0f, level.DepotFloorHeight, level.HasPockets ? level.PocketFloorZ : level.DepotBottom));
            Vector3 b = root.TransformPoint(new Vector3(grid.Board.Width * cell, level.DepotFloorHeight, grid.Board.Height * cell + cell));
            Shader.SetGlobalFloat(PileFloorYId, a.y);
            if (worldRadius > 0f) Shader.SetGlobalFloat(PileRadiusId, worldRadius);
            Shader.SetGlobalVector(PileRectId, new Vector4(Mathf.Min(a.x, b.x), Mathf.Min(a.z, b.z), Mathf.Max(a.x, b.x), Mathf.Max(a.z, b.z)));
        }

        private void OnDisable() => Shader.SetGlobalVector(PileRectId, Vector4.zero);

        private static Mesh CreateQuad()
        {
            var mesh = new Mesh { name = "Ball Contact Shadow", hideFlags = HideFlags.DontSave };
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f),
                new Vector3(0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, -0.5f)
            };
            mesh.uv = new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
