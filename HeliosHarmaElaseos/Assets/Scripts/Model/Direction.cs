using System.Collections.Generic;

namespace HeliosHarmaElaseos.Model
{
    public enum Direction
    {
        None,
        Right,
        Left,
        Down,
        Up,
    }

    public static class Directions
    {
        public static readonly IReadOnlyDictionary<Direction, (int x, int y)> Directions2D = new Dictionary<Direction, (int x, int y)>
        {
            { Direction.Right, (1, 0) },
            { Direction.Left, (-1, 0) },
            { Direction.Down, (0, -1) },
            { Direction.Up, (0, 1) }
        };
    }

    public static class Extension4Direction
    {
        public static (int x, int y) Vector(this Direction direction)
        {
            if (!Directions.Directions2D.ContainsKey(direction))
            {
                throw new System.ArgumentException($"Invalid direction: {direction}");
            }
            return Directions.Directions2D[direction];
        }

        public static (int x, int y) Add(this (int x, int y) a, (int x, int y) b)
        {
            return (a.x + b.x, a.y + b.y);
        }

        public static (int x, int y) Mult(this (int x, int y) a, int b)
        {
            return (a.x * b, a.y * b);
        }

        public static bool IsHorizontal(this Direction direction)
        {
            return direction == Direction.Left || direction == Direction.Right;
        }

        public static bool IsVertical(this Direction direction)
        {
            return direction == Direction.Up || direction == Direction.Down;
        }

        public static Direction Opposite(this Direction direction)
        {
            return direction switch
            {
                Direction.Right => Direction.Left,
                Direction.Left => Direction.Right,
                Direction.Up => Direction.Down,
                Direction.Down => Direction.Up,
                _ => throw new System.ArgumentException($"Invalid direction: {direction}"),
            };
        }
    }
}