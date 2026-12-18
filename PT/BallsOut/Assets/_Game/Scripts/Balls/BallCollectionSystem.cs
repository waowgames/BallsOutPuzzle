using System;
using UnityEngine;

namespace BallsOut
{
    public sealed class BallCollectionSystem
    {
        private readonly BallMicroGrid grid;
        private readonly BoxFillSystem fill;
        private readonly BoxCompletionSystem completion;
        // Lowest ball row per macro column: a pocket column's floor is one macro row lower.
        private readonly int[] firstBallRows;
        private readonly int collectionReachRows;
        private readonly int magnetMaxRemaining;
        private readonly int magnetReachRows;
        private readonly int magnetReachColumns;
        private const float MagnetStagger = 0.06f;
        public event Action<BallState, BoxController> OnBallCollected;

        public BallCollectionSystem(BallMicroGrid grid, BoxFillSystem fill, BoxCompletionSystem completion, int sinkReachRows,
            int magnetMaxRemaining = 0, int magnetReachRows = 0, int magnetReachColumns = 0)
        {
            this.grid = grid;
            this.fill = fill;
            this.completion = completion;
            firstBallRows = new int[grid.Board.Width];
            for (int x = 0; x < firstBallRows.Length; x++) firstBallRows[x] = grid.Board.Definition.ColumnFirstBallRow(x);
            // The ordinary downward intake already reaches the lowest two rows.
            collectionReachRows = Mathf.Clamp(sinkReachRows, 2, 3);
            this.magnetMaxRemaining = Mathf.Max(0, magnetMaxRemaining);
            this.magnetReachRows = Mathf.Max(0, magnetReachRows);
            this.magnetReachColumns = Mathf.Max(0, magnetReachColumns);
        }

        // A box needing its last few balls pulls matching ones from close above it.
        // Dragged boxes can do this before gravity advances; standing boxes wait for the pile to settle.
        internal bool PullStragglers(bool inTransitOnly = false)
        {
            if (magnetMaxRemaining <= 0 || magnetReachRows <= 0) return false;
            bool any = false;
            BoxController previous = null;
            for (int x = 0; x < grid.Width; x++)
            {
                BoxController box = MouthBox(x);
                // Each run of mouth columns under one box is handled once, from its left end.
                if (box == null || box == previous) { previous = box; continue; }
                previous = box;
                if (inTransitOnly && !box.IsInTransit || !box.CanCollect(box.ActiveColor) ||
                    box.Capacity - box.CurrentFill > magnetMaxRemaining)
                    continue;
                int right = x;
                while (right + 1 < grid.Width && MouthBox(right + 1) == box) right++;
                any |= PullInto(box, x, right);
            }
            return any;
        }

        // First ball row over a micro column; its mouth is the row below.
        internal int FirstBallRow(int microX)
        {
            int column = Mathf.Clamp(Mathf.FloorToInt((float)microX / LevelDefinition.MicroResolution), 0, firstBallRows.Length - 1);
            return firstBallRows[column];
        }

        private BoxController MouthBox(int x) => grid.Board.GetBox(BallMicroGrid.ToMacro(new Vector2Int(x, FirstBallRow(x) - 1)));

        private bool PullInto(BoxController box, int left, int right)
        {
            float delay = 0f;
            bool any = false;
            // Lowest rows first, so the pile barely shifts. Rows count up from each column's own floor.
            for (int dy = 0; dy < magnetReachRows && box.CurrentFill < box.Capacity; dy++)
                for (int x = left - magnetReachColumns; x <= right + magnetReachColumns && box.CurrentFill < box.Capacity; x++)
                {
                    int y = FirstBallRow(x) + dy;
                    if (y >= grid.Height) continue;
                    BallState ball = grid.Get(new Vector2Int(x, y));
                    if (ball == null || ball.Color != box.ActiveColor) continue;
                    // Never across a reservoir divider.
                    int target = Mathf.Clamp(x, left, right);
                    if (!grid.CanTravel(ball.Cell, new Vector2Int(target, FirstBallRow(target)))) continue;
                    Collect(ball, box, delay);
                    delay += MagnetStagger;
                    any = true;
                }
            return any;
        }

        public bool CanEnter(BallState ball, Vector2Int destination)
        {
            int row = ball.Cell.y - FirstBallRow(ball.Cell.x);
            if (row < 0 || row >= collectionReachRows) return false;
            // Only a column's mouth cell takes balls: a pocket ball never cuts the corner into
            // the box under the grid cell beside it.
            if (destination.y >= 0 && destination.y / LevelDefinition.MicroResolution != FirstBallRow(destination.x) / LevelDefinition.MicroResolution - 1)
                return false;
            // Collection precedes the ball-area mask check: a box at the storage
            // boundary can accept balls, but an empty storage cell never can.
            BoxController box = grid.Board.GetBox(BallMicroGrid.ToMacro(destination));
            return box != null && box.CanCollect(ball.Color);
        }

        internal bool TryCollect(BallState ball, Vector2Int destination)
        {
            if (!CanEnter(ball, destination)) return false;
            Collect(ball, grid.Board.GetBox(BallMicroGrid.ToMacro(destination)), 0f);
            return true;
        }

        // Booster path: the ball flies straight into the box from anywhere in the pile.
        internal void Collect(BallState ball, BoxController box, float delay)
        {
            box.RecordCollection();
            grid.Remove(ball);
            fill.Collect(ball, box, delay);
            completion.Enqueue(box);
            box.NotifyCollection();
            OnBallCollected?.Invoke(ball, box);
        }
    }
}
