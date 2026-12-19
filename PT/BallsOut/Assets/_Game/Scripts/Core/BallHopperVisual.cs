using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BallsOut
{
    // The reservoir, funnel and lower frame share one surface and five shared materials.
    [ExecuteAlways, RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class BallHopperVisual : MonoBehaviour
    {
        private const int FrameFloorMaterial = 0;
        // BoardRimMesh's flat rail top.
        private const int RimTopMaterial = 2;
        private const int DepotFloorMaterial = 4;
        private const float NeckRadius = 0.42f;
        // How far a bar runs past its last cell: under the frame, or as far as a pocket wall's flat top.
        private const float FrameTuck = 0.15f;
        private const float PostTuck = BoardRimMesh.LipWidth;
        // How far a pocket wall follows the bars it turns into, and where a bar's rounded back starts.
        private const float WallTurn = 0.2f;
        private const float DividerBack = 0.24f;
        // The dark joint between the top row of tiles and the wall behind it. It stands just in front of
        // the wall and above the depot floor (0.13), whose front edge would otherwise show as a line.
        private const float JointHeight = 0.19f;
        private const float JointInset = 0.006f;
        private const int NeckSteps = 10;
        private const string ShadowName = "Board Shadow";
        private const float ShadowPixelsPerCell = 12f;
        // Between the desk top (-0.33) and the board floor, so the board hides the blob's core.
        private const float ShadowHeight = -0.2f;
        [SerializeField] private LevelDefinition level;
        [SerializeField] private Material shadowMaterial;
        [Tooltip("Drop shadow shift in macro cells; negative Y falls toward the bottom of the screen.")]
        [SerializeField] private Vector2 shadowOffset = new Vector2(0.06f, -0.32f);
        [SerializeField, Range(0.05f, 1f)] private float shadowSoftness = 0.34f;
        private Mesh generatedMesh;
        private float shoulderLeft, shoulderRight;
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<Vector3> normals = new List<Vector3>();
        private readonly List<BoardRimMesh.Edge> rimEdges = new List<BoardRimMesh.Edge>();
        private readonly List<Vector3> neckOutline = new List<Vector3>();
        private readonly List<int>[] triangles =
            { new List<int>(), new List<int>(), new List<int>(), new List<int>(), new List<int>() };

        public void Initialize(LevelDefinition definition)
        {
            level = definition;
            Rebuild();
        }

        private void OnEnable() => Rebuild();
        private void OnDisable() => ReleaseMesh();
        private void OnDestroy() => SoftShadowMask.Release(ShadowRenderer);

        private MeshRenderer ShadowRenderer
        {
            get
            {
                Transform shadow = transform.Find(ShadowName);
                return shadow != null ? shadow.GetComponent<MeshRenderer>() : null;
            }
        }

        private void ReleaseMesh()
        {
            if (generatedMesh == null) return;
            GetComponent<MeshFilter>().sharedMesh = null;
            if (Application.isPlaying) Destroy(generatedMesh);
            else DestroyImmediate(generatedMesh);
            generatedMesh = null;
        }

        private void Rebuild()
        {
            ReleaseMesh();
            MeshRenderer shadow = ShadowRenderer;
            if (level == null || level.macroGridWidth < 1 || level.lowerGridHeight < 1 ||
                level.ballAreaMacroHeight < 1 || level.macroCellSize <= 0f)
            {
                if (shadow != null) shadow.gameObject.SetActive(false);
                return;
            }
            // Retire the old rectangular art so only the generated board is visible.
            foreach (Transform child in transform)
                if (child.name != ShadowName) child.gameObject.SetActive(false);
            Transform oldFrame = transform.parent != null ? transform.parent.Find("PF_BoardFrame") : null;
            if (oldFrame != null) oldFrame.gameObject.SetActive(false);
            vertices.Clear();
            normals.Clear();
            rimEdges.Clear();
            foreach (var submesh in triangles) submesh.Clear();
            if (level.hopperMicroRows > 0) PlanNeck();
            // Grid, reservoir and funnel share one base height, so their outline is a single unbroken rail.
            BuildLowerFrame();
            BuildPockets();
            BuildChambers();
            BuildReservoir();
            if (level.hopperMicroRows > 0) BuildHopper();
            if (level.HasConveyor) BuildConveyor();
            BoardRimMesh.Append(rimEdges, BoardRimMesh.Frame, level.macroCellSize, vertices, normals, triangles);
            // The divider is swept on its own so its ends tuck into the side rails instead of rerouting them.
            rimEdges.Clear();
            BuildDivider();
            BoardRimMesh.Append(rimEdges, BoardRimMesh.Bar, level.macroCellSize, vertices, normals, triangles);
            rimEdges.Clear();
            BuildPocketWalls();
            BoardRimMesh.Append(rimEdges, BoardRimMesh.Post, level.macroCellSize, vertices, normals, triangles);
            rimEdges.Clear();
            BuildPocketWallEnds();
            BoardRimMesh.Append(rimEdges, BoardRimMesh.Post, level.macroCellSize, vertices, normals, triangles);
            rimEdges.Clear();
            BuildChamberWalls();
            BoardRimMesh.Append(rimEdges, BoardRimMesh.Post, level.macroCellSize, vertices, normals, triangles);
            rimEdges.Clear();
            BuildReservoirDividers();
            if (level.HasConveyor) BuildConveyorSlats();
            BoardRimMesh.Append(rimEdges, BoardRimMesh.Slat, level.macroCellSize, vertices, normals, triangles);
            generatedMesh = new Mesh { name = "Level Board Surface", hideFlags = HideFlags.DontSave };
            if (vertices.Count > 65535) generatedMesh.indexFormat = IndexFormat.UInt32;
            generatedMesh.SetVertices(vertices);
            generatedMesh.subMeshCount = triangles.Length;
            for (int i = 0; i < triangles.Length; i++) generatedMesh.SetTriangles(triangles[i], i);
            generatedMesh.SetNormals(normals);
            generatedMesh.RecalculateBounds();
            GetComponent<MeshFilter>().sharedMesh = generatedMesh;
            var renderer = GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            BuildShadow(shadow);
        }

        // The finished board mesh is its own silhouette, rim corners and funnel included.
        private void BuildShadow(MeshRenderer shadow)
        {
            if (shadowMaterial == null)
            {
                if (shadow != null) shadow.gameObject.SetActive(false);
                return;
            }
            float s = level.macroCellSize;
            Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
            foreach (Vector3 v in vertices)
            {
                min = Vector2.Min(min, new Vector2(v.x, v.z));
                max = Vector2.Max(max, new Vector2(v.x, v.z));
            }
            var mask = new SoftShadowMask(Rect.MinMaxRect(min.x, min.y, max.x, max.y),
                ShadowPixelsPerCell / s, shadowSoftness * s);
            foreach (var submesh in triangles)
                for (int i = 0; i < submesh.Count; i += 3)
                    mask.AddTriangle(XZ(vertices[submesh[i]]), XZ(vertices[submesh[i + 1]]), XZ(vertices[submesh[i + 2]]));
            if (shadow == null) shadow = SoftShadowMask.CreateRenderer(transform, shadowMaterial, ShadowName);
            shadow.sharedMaterial = shadowMaterial;
            shadow.gameObject.SetActive(true);
            mask.ApplyTo(shadow, ShadowHeight, shadowOffset * s, 1f);
        }

        private static Vector2 XZ(Vector3 p) => new Vector2(p.x, p.z);

        // Grid cells with a frame floor: usable or blocked. Pockets belong to the reservoir instead.
        private bool Lower(int x, int y)
        {
            CellKind kind = level.lowerGridMask.Get(new Vector2Int(x, y), level.macroGridWidth, level.lowerGridHeight);
            return kind == CellKind.Usable || kind == CellKind.Blocked;
        }

        private bool Pocket(int x, int y) => y == level.lowerGridHeight - 1 && level.IsPocket(x);

        private bool Chamber(int x, int y) => level.IsChamber(new Vector2Int(x, y));

        // Inside the board's outline below the reservoir: grid cells, pockets and chambers alike.
        private bool Board(int x, int y) => Lower(x, y) || Pocket(x, y) || Chamber(x, y);

        private bool Depot(int x, int y) => level.ballAreaMask.Get(new Vector2Int(x, y),
            level.macroGridWidth, level.ballAreaMacroHeight) == CellKind.Usable;

        private void BuildLowerFrame()
        {
            float s = level.macroCellSize;
            for (int y = 0; y < level.lowerGridHeight; y++)
                for (int x = 0; x < level.macroGridWidth; x++)
                {
                    if (!Lower(x, y)) continue;
                    float left = x * s, right = left + s, bottom = y * s, top = bottom + s;
                    Floor(FrameFloorMaterial, left, right, bottom, top, 0.025f * s);
                    if (!Board(x - 1, y)) Rail(P(left, bottom), P(left, top));
                    if (!Board(x + 1, y)) Rail(P(right, top), P(right, bottom));
                    if (!Board(x, y - 1)) Rail(P(right, bottom), P(left, bottom));
                    bool joinsDepot = y == level.lowerGridHeight - 1 && Depot(x, 0);
                    if (!Board(x, y + 1) && !joinsDepot) Rail(P(left, top), P(right, top));
                    if (!Lower(x, y + 1)) WallJoint(x, y);
                }
        }

        // Covers the foot of the lit wall above a cell, so the gap over its tile is as dark as the
        // joints between tiles.
        private void WallJoint(int x, int y)
        {
            float s = level.macroCellSize;
            float left = x * s, right = left + s;
            float z = (y + 1 - JointInset) * s;
            Vector3 lift = Vector3.up * (JointHeight * s);
            Quad(FrameFloorMaterial, P(left, z), P(left, z) + lift, P(right, z) + lift, P(right, z));
        }

        // A pocket is reservoir floor sunk into the grid's top row, from the row's bottom edge up.
        private void BuildPockets()
        {
            float s = level.macroCellSize;
            int y = level.lowerGridHeight - 1;
            float bottom = y * s, top = level.DepotBottom;
            for (int x = 0; x < level.macroGridWidth; x++)
            {
                if (!Pocket(x, y)) continue;
                float left = x * s, right = left + s;
                // Stops inside a wall to the grid, whose leaning lip would let the floor's edge through.
                float inset = BallMicroGrid.PocketWall * 0.5f * s;
                Floor(DepotFloorMaterial, left + (Lower(x - 1, y) ? inset : 0f),
                    right - (Lower(x + 1, y) ? inset : 0f), bottom, top, level.DepotFloorHeight);
                if (!Board(x - 1, y)) Rail(P(left, bottom), P(left, top));
                if (!Board(x + 1, y)) Rail(P(right, top), P(right, bottom));
                if (!Board(x, y - 1)) Rail(P(right, bottom), P(left, bottom));
            }
        }

        // A chamber is an island of reservoir floor among the grid cells.
        private void BuildChambers()
        {
            float s = level.macroCellSize;
            float inset = BallMicroGrid.PocketWall * 0.5f * s;
            for (int y = 0; y < level.lowerGridHeight - 1; y++)
                for (int x = 0; x < level.macroGridWidth; x++)
                {
                    if (!Chamber(x, y)) continue;
                    float left = x * s, right = left + s, bottom = y * s, top = bottom + s;
                    Floor(DepotFloorMaterial, left + (Lower(x - 1, y) ? inset : 0f), right - (Lower(x + 1, y) ? inset : 0f),
                        bottom + (Lower(x, y - 1) ? inset : 0f), top - (Lower(x, y + 1) ? inset : 0f), level.DepotFloorHeight);
                    if (!Board(x - 1, y)) Rail(P(left, bottom), P(left, top));
                    if (!Board(x + 1, y)) Rail(P(right, top), P(right, bottom));
                    if (!Board(x, y - 1)) Rail(P(right, bottom), P(left, bottom));
                    if (!Board(x, y + 1)) Rail(P(left, top), P(right, top));
                }
        }

        // Thin walls between a chamber and the grid cells around it, with their faces on the cell
        // boundaries. They run counterclockwise, which keeps their bodies inside the chamber, and their
        // ends tuck under the frame where the chamber meets the board's outline.
        private void BuildChamberWalls()
        {
            for (int y = 0; y < level.lowerGridHeight - 1; y++)
                for (int x = 0; x < level.macroGridWidth; x++)
                {
                    if (!Chamber(x, y)) continue;
                    bool left = !Board(x - 1, y), right = !Board(x + 1, y), bottom = !Board(x, y - 1), top = !Board(x, y + 1);
                    if (Lower(x, y - 1)) ChamberWall(x, y, x + 1, y, left, right);
                    if (Lower(x + 1, y)) ChamberWall(x + 1, y, x + 1, y + 1, bottom, top);
                    if (Lower(x, y + 1)) ChamberWall(x + 1, y + 1, x, y + 1, right, left);
                    if (Lower(x - 1, y)) ChamberWall(x, y + 1, x, y, top, bottom);
                }
        }

        private void ChamberWall(int fromX, int fromY, int toX, int toY, bool tuckFrom, bool tuckTo)
        {
            float s = level.macroCellSize;
            Vector3 from = P(fromX * s, fromY * s), to = P(toX * s, toY * s);
            Vector3 tuck = (to - from).normalized * (FrameTuck * s);
            Rail(tuckFrom ? from - tuck : from, tuckTo ? to + tuck : to);
        }

        private void BuildReservoir()
        {
            float s = level.macroCellSize;
            bool hopper = level.hopperMicroRows > 0;
            int endRow = hopper ? level.HopperStartRow : level.ballAreaMacroHeight * LevelDefinition.MicroResolution;
            for (int y = 0; y * LevelDefinition.MicroResolution < endRow; y++)
                for (int x = 0; x < level.macroGridWidth; x++)
                {
                    if (!Depot(x, y)) continue;
                    float left = x * s, right = left + s;
                    float bottom = y == 0 ? level.DepotBottom : level.BallRowZ(y * LevelDefinition.MicroResolution - 0.5f);
                    int nextRow = Mathf.Min((y + 1) * LevelDefinition.MicroResolution, endRow);
                    float top = level.BallRowZ(nextRow - 0.5f);
                    Floor(DepotFloorMaterial, left, right, bottom, top, level.DepotFloorHeight);
                    if (!Depot(x - 1, y)) Rail(P(left, bottom), P(left, top));
                    if (!Depot(x + 1, y)) Rail(P(right, top), P(right, bottom));
                    bool joinsGrid = y == 0 && Board(x, level.lowerGridHeight - 1);
                    if (!Depot(x, y - 1) && !joinsGrid) Rail(P(right, bottom), P(left, bottom));
                    if (hopper && nextRow == endRow)
                    {
                        // Shoulders are walled up to the rounded neck, which the funnel outline continues.
                        if (left < shoulderLeft) Rail(P(left, top), P(Mathf.Min(right, shoulderLeft), top));
                        if (right > shoulderRight) Rail(P(Mathf.Max(left, shoulderRight), top), P(right, top));
                    }
                    else if (!Depot(x, y + 1) && !(level.HasConveyor && y == level.ballAreaMacroHeight - 1))
                    {
                        if (y == level.ballAreaMacroHeight - 1 && level.HasFeederAt(x)) BuildFeeder(left, right, top);
                        else Rail(P(left, top), P(right, top));
                    }
                }
        }

        // A feeder tube: the reservoir's top rail opens into a one-column channel that is walled
        // and capped like the rest of the board.
        private void BuildFeeder(float left, float right, float bottom)
        {
            float top = level.FeederTop;
            Floor(DepotFloorMaterial, left, right, bottom, top, level.DepotFloorHeight);
            Rail(P(left, bottom), P(left, top));
            Rail(P(left, top), P(right, top));
            Rail(P(right, top), P(right, bottom));
        }

        // The conveyor continues the reservoir upwards as one plate: its runs over the full width, and
        // a one-column chute through the top frame over the end of the highest run.
        private void BuildConveyor()
        {
            float s = level.macroCellSize;
            float width = level.macroGridWidth * s, bottom = level.DepotTop;
            float top = ConveyorTrack.Top(level), chute = ConveyorTrack.ChuteTop(level);
            bool left = ConveyorTrack.ChuteLeft(level);
            float chuteLeft = ConveyorTrack.ChuteColumn(level) * s;
            Floor(DepotFloorMaterial, 0f, width, bottom, top, level.DepotFloorHeight);
            Floor(DepotFloorMaterial, chuteLeft, chuteLeft + s, top, chute, level.DepotFloorHeight);
            // Clockwise like the reservoir rails, whose side walls end where these begin.
            Rail(P(0f, bottom), P(0f, left ? chute : top));
            if (left)
            {
                Rail(P(0f, chute), P(s, chute));
                Rail(P(s, chute), P(s, top));
                Rail(P(s, top), P(width, top));
            }
            else
            {
                Rail(P(0f, top), P(width - s, top));
                Rail(P(width - s, top), P(width - s, chute));
                Rail(P(width - s, chute), P(width, chute));
            }
            Rail(P(width, left ? top : chute), P(width, bottom));
            // The pocket the lowest run leaves beside the gate is decked over flush with the frame top.
            int column = level.conveyor.column;
            float pocketLeft = ConveyorTrack.FirstLeft(level) ? (column + 1) * s : 0f;
            float pocketRight = ConveyorTrack.FirstLeft(level) ? width : column * s;
            float z = ConveyorTrack.Base(level);
            if (pocketRight > pocketLeft) Floor(RimTopMaterial, pocketLeft, pocketRight, z, z + s, BoardRimMesh.RimHeight * s);
        }

        // Slats: one over the reservoir with the gate left open, one between each pair of runs that
        // leaves a U-turn at the wall its lower run heads for, and one closing off the pocket the
        // lowest run leaves beside the gate. Wall ends tuck under the side frames.
        private void BuildConveyorSlats()
        {
            float s = level.macroCellSize;
            int width = level.macroGridWidth, column = level.conveyor.column, runs = ConveyorTrack.Runs(level);
            float tuck = 0.15f * s, z = ConveyorTrack.Base(level);
            int gateLeft = ConveyorTrack.GateLeft(level), gateRight = ConveyorTrack.GateRight(level);
            if (gateLeft > 0) Rail(P(-tuck, z), P(gateLeft * s, z));
            if (gateRight < width - 1) Rail(P((gateRight + 1) * s, z), P(width * s + tuck, z));
            float pocketTop = z + s + (runs == 1 ? tuck : 0f);
            if (ConveyorTrack.FirstLeft(level) && column < width - 1)
                Rail(P((column + 1) * s, pocketTop), P((column + 1) * s, z));
            else if (!ConveyorTrack.FirstLeft(level) && column > 0)
                Rail(P(column * s, z), P(column * s, pocketTop));
            for (int run = 0; run < runs - 1; run++)
            {
                float y = z + (run + 1) * s;
                if (ConveyorTrack.HeadsLeft(level, run)) Rail(P(s, y), P(width * s + tuck, y));
                else Rail(P(-tuck, y), P((width - 1) * s, y));
            }
        }

        private float Center => level.macroGridWidth * level.macroCellSize * 0.5f;
        private Vector3 Mirror(Vector3 p) => new Vector3(2f * Center - p.x, p.y, p.z);

        // Rounds the concave neck so the funnel wall flows into the shoulder and its rail
        // stays clear of the reservoir balls below.
        private void PlanNeck()
        {
            float bottom = level.BallRowZ(level.HopperStartRow - 0.5f);
            float neck = level.HopperHalfWidth(level.HopperStartRow - 0.5f);
            float mouth = level.HopperHalfWidth(level.ballAreaMacroHeight * LevelDefinition.MicroResolution - 0.5f);
            Vector3 a = P(Center - neck, bottom), d = P(Center - mouth, level.DepotTop);
            Vector3 wall = (d - a).normalized;
            float half = Vector3.Angle(Vector3.left, wall) * Mathf.Deg2Rad * 0.5f;
            float reach = Mathf.Min(NeckRadius * level.macroCellSize / Mathf.Tan(half),
                0.45f * Mathf.Min((d - a).magnitude, Center - neck));
            float radius = reach * Mathf.Tan(half);
            Vector3 start = a + Vector3.left * reach, end = a + wall * reach;
            Vector3 pivot = a + (Vector3.left + wall).normalized * (radius / Mathf.Sin(half));
            float sweep = Vector3.SignedAngle(start - pivot, end - pivot, Vector3.up);
            neckOutline.Clear();
            neckOutline.Add(a);
            for (int i = 0; i <= NeckSteps; i++)
                neckOutline.Add(pivot + Quaternion.AngleAxis(sweep * i / NeckSteps, Vector3.up) * (start - pivot));
            neckOutline.Add(d);
            shoulderLeft = start.x;
            shoulderRight = Mirror(start).x;
        }

        private void BuildHopper()
        {
            // neckOutline: [neck corner, rounded neck..., mouth corner] for the left wall.
            Vector3 lift = Vector3.up * level.DepotFloorHeight;
            Vector3 a = neckOutline[0], d = neckOutline[neckOutline.Count - 1];
            Quad(DepotFloorMaterial, a + lift, Mirror(a) + lift, Mirror(d) + lift, d + lift);
            for (int i = 1; i < neckOutline.Count - 2; i++)
            {
                Triangle(DepotFloorMaterial, a + lift, neckOutline[i] + lift, neckOutline[i + 1] + lift);
                Triangle(DepotFloorMaterial, Mirror(a) + lift, Mirror(neckOutline[i]) + lift, Mirror(neckOutline[i + 1]) + lift);
            }
            for (int i = 1; i < neckOutline.Count - 1; i++) Rail(neckOutline[i], neckOutline[i + 1]);
            Rail(d, Mirror(d));
            for (int i = neckOutline.Count - 1; i > 1; i--) Rail(Mirror(neckOutline[i]), Mirror(neckOutline[i - 1]));
        }

        private void BuildDivider()
        {
            float s = level.macroCellSize;
            float z = level.DepotBottom;
            int top = level.lowerGridHeight - 1;
            // Ends stop mid-frame so each cap hides inside it as a clean T; at a pocket's wall they
            // end inside its flat top, which is flush with theirs, so they read as one piece.
            // The bar's lip faces the grid, so its body sits on the reservoir side of the seam.
            for (int x = 0; x < level.macroGridWidth; x++)
            {
                if (!Lower(x, top) || !Depot(x, 0)) continue;
                bool joinsLeft = Lower(x - 1, top) && Depot(x - 1, 0);
                bool joinsRight = Lower(x + 1, top) && Depot(x + 1, 0);
                float left = x * s - (joinsLeft ? 0f : Pocket(x - 1, top) ? PostTuck * s : FrameTuck * s);
                float right = (x + 1) * s + (joinsRight ? 0f : Pocket(x + 1, top) ? PostTuck * s : FrameTuck * s);
                Rail(P(left, z), P(right, z));
            }
            // A pocket's floor meets the grid row below it with the same bar.
            float floor = level.PocketFloorZ;
            for (int x = 0; x < level.macroGridWidth; x++)
            {
                if (!Pocket(x, top) || !Lower(x, top - 1)) continue;
                bool joinsLeft = Pocket(x - 1, top) && Lower(x - 1, top - 1);
                bool joinsRight = Pocket(x + 1, top) && Lower(x + 1, top - 1);
                float left = x * s - (joinsLeft ? 0f : Lower(x - 1, top) ? -PostTuck * s : FrameTuck * s);
                float right = (x + 1) * s + (joinsRight ? 0f : Lower(x + 1, top) ? -PostTuck * s : FrameTuck * s);
                Rail(P(left, floor), P(right, floor));
            }
        }

        // The wall between a pocket and the grid cell beside it. Its face is on the cell boundary and
        // its body on the pocket's side, like the bars'. It turns the corner into the pocket's floor
        // bar below and the reservoir's divider above, so the lip runs on unbroken.
        private void BuildPocketWalls()
        {
            int top = level.lowerGridHeight - 1;
            for (int boundary = 1; boundary < level.macroGridWidth; boundary++)
            {
                if (!PocketWall(boundary, out int pocket, out int grid)) continue;
                float side = grid > pocket ? 1f : -1f;
                float s = level.macroCellSize, x = boundary * s;
                float bottom = level.PocketFloorZ, divider = level.DepotBottom;
                bool joinsFloor = Lower(pocket, top - 1), joinsDivider = Depot(grid, 0);
                // Without a bar to turn into, the end tucks under the frame instead.
                Vector3 low = P(x, joinsFloor ? bottom : bottom - FrameTuck * s);
                Vector3 high = P(x, joinsDivider ? divider : divider + FrameTuck * s);
                if (joinsFloor) WallRail(P(x - side * WallTurn * s, bottom), low, side);
                WallRail(low, high, side);
                if (joinsDivider) WallRail(high, P(x + side * WallTurn * s, divider), side);
            }
        }

        // Carries the pocket side of the wall on along the divider's end, up to its rounded back.
        private void BuildPocketWallEnds()
        {
            float s = level.macroCellSize, z = level.DepotBottom;
            for (int boundary = 1; boundary < level.macroGridWidth; boundary++)
                if (PocketWall(boundary, out int pocket, out int grid) && Depot(grid, 0))
                    WallRail(P(boundary * s, z), P(boundary * s, z + DividerBack * s), grid > pocket ? 1f : -1f);
        }

        private bool PocketWall(int boundary, out int pocket, out int grid)
        {
            int top = level.lowerGridHeight - 1;
            bool left = Pocket(boundary - 1, top);
            pocket = left ? boundary - 1 : boundary;
            grid = left ? boundary : boundary - 1;
            return Pocket(pocket, top) && Lower(grid, top);
        }

        // Rails keep their body on the left of their direction; a pocket on the right mirrors the wall.
        private void WallRail(Vector3 from, Vector3 to, float side)
        {
            if (side > 0f) Rail(from, to);
            else Rail(to, from);
        }

        private void BuildReservoirDividers()
        {
            if (level.reservoirDividerColumns == null) return;
            float size = level.macroCellSize;
            // Centred on the column boundary; both ends run into the mid-line of the bar and top frame.
            foreach (int column in level.reservoirDividerColumns)
            {
                float x = column * size;
                // Beside a tube mouth there is no top rail to tuck under; the slat ends at the lattice top.
                // Under a conveyor it meets the slat that walls the belt off from the reservoir.
                bool mouth = level.HasFeederAt(column - 1) || level.HasFeederAt(column);
                float top = level.HasConveyor ? ConveyorTrack.Base(level) : level.DepotTop + (mouth ? 0f : 0.15f * size);
                Rail(P(x, level.DepotBottom + 0.15f * size), P(x, top));
            }
        }

        private static Vector3 P(float x, float z) => new Vector3(x, 0f, z);

        private void Floor(int material, float left, float right, float bottom, float top, float height)
        {
            Vector3 lift = Vector3.up * height;
            Quad(material, P(left, bottom) + lift, P(right, bottom) + lift,
                P(right, top) + lift, P(left, top) + lift);
        }

        private void Rail(Vector3 from, Vector3 to)
        {
            rimEdges.Add(new BoardRimMesh.Edge(from, to));
        }

        private void Quad(int material, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            Triangle(material, a, b, c);
            Triangle(material, a, c, d);
        }

        private void Triangle(int material, Vector3 a, Vector3 b, Vector3 c)
        {
            int start = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c);
            for (int i = 0; i < 3; i++) normals.Add(Vector3.up);
            var indices = triangles[material];
            // Unity treats clockwise-from-above as front facing.
            bool upward = Vector3.Cross(b - a, c - a).y >= 0f;
            indices.Add(start); indices.Add(upward ? start + 1 : start + 2); indices.Add(upward ? start + 2 : start + 1);
        }
    }
}
