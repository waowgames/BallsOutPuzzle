using System.Collections.Generic;
using UnityEngine;

namespace BallsOut
{
    [CreateAssetMenu(menuName = "Balls Out/Level")]
    public sealed class LevelDefinition : LevelData
    {
        public const int MicroResolution = 4;
        public const int FillLayers = 3;
        [Min(1)] public int macroGridWidth = 7;
        [Min(1)] public int lowerGridHeight = 4;
        [Min(1)] public int ballAreaMacroHeight = 6;
        [Tooltip("0 = flat reservoir. Use 6–8 rows for a compact funnel on high-ball-count levels.")]
        [Min(0)] public int hopperMicroRows;
        [Min(0.01f)] public float macroCellSize = 1f;
        public bool denseBoxFill;
        [Min(1)] public int fillLayers = FillLayers;
        [Tooltip("Balls per box cell edge, per layer: 4 = 16 balls per cell, 3 = 9, 2 = 4. Lower values need fewer reservoir balls, so the board stays compact.")]
        [Range(1, MicroResolution)] public int boxSlotsPerSide = MicroResolution;
        [Tooltip("Macro-column boundaries that separate reservoir chambers. The outlet below stays open.")]
        public List<int> reservoirDividerColumns = new List<int>();
        public CellMask lowerGridMask = new CellMask();
        public CellMask ballAreaMask = new CellMask();
        public List<BoxSpawnData> boxes = new List<BoxSpawnData>();
        public List<BallSpawnData> balls = new List<BallSpawnData>();
        [Tooltip("Tubes on the reservoir's top edge. Each drops its queue into the top row below it whenever a site there is free.")]
        public List<BallFeederData> feeders = new List<BallFeederData>();
        [Tooltip("Conveyor over the reservoir: its queue rides a serpentine track down to a one-column gate. Empty queue = no conveyor.")]
        public BallConveyorData conveyor = new BallConveyorData();
        [Tooltip("Stone blocks over lower-grid cells. Boxes cannot pass them; every completed box chips one off " +
            "their count, and at zero they crumble and free their cells.")]
        public List<BoardObstacleData> obstacles = new List<BoardObstacleData>();
        [Tooltip("Chained box pairs. A box drags its partner along once the chain between them is taut.")]
        public List<BoxLinkData> links = new List<BoxLinkData>();
        [Tooltip("Editor dense-field authoring palette; runtime uses the explicit balls list.")]
        public List<BallColorDefinition> palette = new List<BallColorDefinition>();
        public int FillLayerCount => fillLayers > 0 ? fillLayers : FillLayers;
        public int BoxSlotsPerSide => boxSlotsPerSide > 0 ? Mathf.Min(boxSlotsPerSide, MicroResolution) : MicroResolution;
        public int SlotsPerLayer(BoxShapeDefinition shape) => shape.FillSlotsPerLayer(denseBoxFill, BoxSlotsPerSide);
        public int BoxCapacity(BoxShapeDefinition shape) => SlotsPerLayer(shape) * FillLayerCount;
        public int TotalHeight => lowerGridHeight + ballAreaMacroHeight;
        public int HopperStartRow => ballAreaMacroHeight * MicroResolution - hopperMicroRows;
        public float BallRowSpacing => macroCellSize * 0.24f * 0.8660254f;
        public float DepotBottom => lowerGridHeight * macroCellSize;
        public float DepotTop => BallRowZ(ballAreaMacroHeight * MicroResolution - 0.5f);
        // Feeder tubes continue the reservoir lattice for this many ball rows above its top edge.
        public const int FeederRows = 8;
        public bool HasFeeders => feeders != null && feeders.Count > 0;
        public float FeederTop => BallRowZ(ballAreaMacroHeight * MicroResolution + FeederRows - 0.5f);
        public bool HasObstacles => obstacles != null && obstacles.Count > 0;
        public bool HasConveyor => conveyor != null && conveyor.queue != null && conveyor.queue.Count > 0;
        // Highest point of the board art: the tube caps or the conveyor's chute, with their counters.
        public float BoardTop => HasConveyor ? ConveyorTrack.ChuteTop(this) + macroCellSize * 0.3f
            : HasFeeders ? FeederTop + macroCellSize * 0.3f : DepotTop;

        public bool HasFeederAt(int column)
        {
            if (feeders == null) return false;
            foreach (BallFeederData feeder in feeders)
                if (feeder != null && feeder.column == column) return true;
            return false;
        }
        // Balls rest on this; the rails share the grid's base so the whole outline is one piece.
        public float DepotFloorHeight => macroCellSize * 0.13f;

        // Leave clearance for the rounded divider at the front of the reservoir.
        public float BallRowZ(float row) => DepotBottom + macroCellSize * 0.47f + row * BallRowSpacing;

        public float BallColumnX(int x, int row) => macroGridWidth * macroCellSize * 0.02f +
            (x + 0.5f + ((row & 1) == 0 ? -0.25f : 0.25f)) * macroCellSize * 0.24f;

        public float HopperHalfWidth(float row) => Mathf.Lerp(macroCellSize * 0.68f,
            macroGridWidth * macroCellSize * 0.43f,
            Mathf.Clamp01((row - HopperStartRow + 0.5f) / Mathf.Max(1, hopperMicroRows)));

        public CellKind GetCell(Vector2Int cell) => cell.y < lowerGridHeight
            ? lowerGridMask.Get(cell, macroGridWidth, lowerGridHeight)
            : ballAreaMask.Get(cell - new Vector2Int(0, lowerGridHeight), macroGridWidth, ballAreaMacroHeight);

        // A pocket: a top-row lower-grid cell marked Reservoir, under a usable reservoir cell. The
        // reservoir dips one macro row into the grid there, beside the boxes on that row.
        public bool IsPocket(int macroX) => lowerGridHeight > 0 &&
            lowerGridMask.Get(new Vector2Int(macroX, lowerGridHeight - 1), macroGridWidth, lowerGridHeight) == CellKind.Reservoir &&
            ballAreaMask.Get(new Vector2Int(macroX, 0), macroGridWidth, ballAreaMacroHeight) == CellKind.Usable;

        public bool HasPockets
        {
            get
            {
                for (int x = 0; x < macroGridWidth; x++)
                    if (IsPocket(x)) return true;
                return false;
            }
        }

        // A chamber: lower-grid cells below the top row marked Reservoir. Walled in between the boxes, it
        // holds its own pile, which boxes empty from its sides or from underneath.
        public bool IsChamber(Vector2Int macro) => macro.y < lowerGridHeight - 1 &&
            lowerGridMask.Get(macro, macroGridWidth, lowerGridHeight) == CellKind.Reservoir;

        // Global micro row of a chamber's floor, for any macro cell in it.
        public int ChamberFirstBallRow(Vector2Int macro)
        {
            while (IsChamber(macro + Vector2Int.down)) macro.y--;
            return macro.y * MicroResolution;
        }

        // Global micro row of the lowest ball site over a macro column; the cell below it is that column's mouth.
        public int ColumnFirstBallRow(int macroX) => (IsPocket(macroX) ? lowerGridHeight - 1 : lowerGridHeight) * MicroResolution;

        // Lowest ball row anywhere: below the reservoir floor when the level has pockets or chambers.
        public int LowestBallRow
        {
            get
            {
                for (int y = 0; y < lowerGridHeight - 1; y++)
                    for (int x = 0; x < macroGridWidth; x++)
                        if (IsChamber(new Vector2Int(x, y))) return y * MicroResolution;
                return (HasPockets ? lowerGridHeight - 1 : lowerGridHeight) * MicroResolution;
            }
        }

        // A pocket's floor is the grid row's bottom edge, so its bar lines up with the grid below.
        public float PocketFloorZ => (lowerGridHeight - 1) * macroCellSize;

        // Ball site depth. Pocket rows (negative) open up a little so the lowest one keeps the
        // reservoir floor's clearance above the pocket's bar.
        public float BallSiteZ(int row) => row >= 0 ? BallRowZ(row)
            : Mathf.LerpUnclamped(BallRowZ(0), PocketFloorZ + macroCellSize * 0.47f, -row / (float)MicroResolution);

        // A chamber's rows share its height evenly, between the clearances of its floor and top walls.
        public float ChamberSiteZ(Vector2Int cell)
        {
            var macro = new Vector2Int(cell.x / MicroResolution, cell.y / MicroResolution);
            int first = ChamberFirstBallRow(macro);
            while (IsChamber(macro + Vector2Int.up)) macro.y++;
            int rows = (macro.y + 1) * MicroResolution - first;
            float bottom = first / MicroResolution * macroCellSize + macroCellSize * 0.4f;
            float top = (macro.y + 1) * macroCellSize - macroCellSize * 0.215f;
            return Mathf.Lerp(bottom, top, (cell.y - first) / (float)(rows - 1));
        }

        // Where balls may rest, in macro cells: the reservoir, its pockets in the grid's top row, and chambers.
        public bool IsReservoirCell(Vector2Int macro) => macro.y >= lowerGridHeight
            ? ballAreaMask.Get(macro - new Vector2Int(0, lowerGridHeight), macroGridWidth, ballAreaMacroHeight) == CellKind.Usable
            : macro.y == lowerGridHeight - 1 ? IsPocket(macro.x) : IsChamber(macro);

        public bool IsBallMicroCell(Vector2Int cell)
        {
            int width = macroGridWidth * MicroResolution;
            int firstRow = lowerGridHeight * MicroResolution;
            int lastRow = TotalHeight * MicroResolution;
            if (cell.x < 0 || cell.x >= width || cell.y < 0 || cell.y >= lastRow ||
                !IsReservoirCell(new Vector2Int(cell.x / MicroResolution, cell.y / MicroResolution)))
                return false;
            int row = cell.y - firstRow;
            if (hopperMicroRows == 0 || row < HopperStartRow) return true;
            float slope = (macroGridWidth * macroCellSize * 0.43f - macroCellSize * 0.68f) /
                (hopperMicroRows * BallRowSpacing);
            // Radius clearance is perpendicular to the sloping wall, not just horizontal.
            float clearance = macroCellSize * 0.13f * Mathf.Sqrt(1f + slope * slope);
            return Mathf.Abs(BallColumnX(cell.x, row) - macroGridWidth * macroCellSize * 0.5f)
                <= HopperHalfWidth(row) - clearance;
        }
    }
}
