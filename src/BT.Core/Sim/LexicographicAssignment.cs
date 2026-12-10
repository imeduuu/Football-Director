using System;

namespace BT.Core.Sim;

/// <summary>
/// Cost made of integer components compared lexicographically (index 0 is the most significant).
/// The solver updates potentials with checked arithmetic so an overflow can never silently change an ordering.
/// </summary>
internal readonly struct LexCost
{
    private readonly long[] _components;

    public LexCost(long[] components)
    {
        _components = components ?? throw new ArgumentNullException(nameof(components));
    }

    public long[] Components => _components;
    public int Length => _components.Length;

    public static int Compare(long[] left, long[] right)
    {
        for (var index = 0; index < left.Length; index++)
        {
            if (left[index] < right[index]) return -1;
            if (left[index] > right[index]) return 1;
        }
        return 0;
    }

    public static int Compare(LexCost left, LexCost right) => Compare(left._components, right._components);
}

/// <summary>
/// Rectangular Hungarian algorithm (rows = slots, columns = players, rows &lt;= columns) over lexicographic costs.
/// Potentials are updated in place with checked arithmetic and arrays only; the result is the minimum-cost
/// assignment. When the cost matrix makes the optimum unique the result does not depend on input order.
/// </summary>
internal static class LexicographicAssignment
{
    /// <summary>Returns, for each row, the zero-based column assigned to it.</summary>
    public static int[] Solve(LexCost[,] cost)
    {
        if (cost is null) throw new ArgumentNullException(nameof(cost));
        var rows = cost.GetLength(0);
        var columns = cost.GetLength(1);
        if (rows == 0 || rows > columns) throw new ArgumentException("The cost matrix needs 1 <= rows <= columns.", nameof(cost));
        var length = cost[0, 0].Length;

        var u = NewVectors(rows + 1, length);
        var v = NewVectors(columns + 1, length);
        var minv = NewVectors(columns + 1, length);
        var minvSet = new bool[columns + 1];
        var matched = new int[columns + 1];
        var way = new int[columns + 1];
        var used = new bool[columns + 1];
        var current = new long[length];
        var delta = new long[length];

        for (var row = 1; row <= rows; row++)
        {
            matched[0] = row;
            var column0 = 0;
            Array.Clear(minvSet, 0, minvSet.Length);
            Array.Clear(used, 0, used.Length);
            do
            {
                used[column0] = true;
                var row0 = matched[column0];
                var deltaSet = false;
                var column1 = 0;
                for (var column = 1; column <= columns; column++)
                {
                    if (used[column]) continue;
                    var edge = cost[row0 - 1, column - 1].Components;
                    for (var k = 0; k < length; k++)
                        current[k] = checked(edge[k] - u[row0][k] - v[column][k]);
                    if (!minvSet[column] || LexCost.Compare(current, minv[column]) < 0)
                    {
                        Array.Copy(current, minv[column], length);
                        minvSet[column] = true;
                        way[column] = column0;
                    }
                    if (!deltaSet || LexCost.Compare(minv[column], delta) < 0)
                    {
                        Array.Copy(minv[column], delta, length);
                        deltaSet = true;
                        column1 = column;
                    }
                }
                for (var column = 0; column <= columns; column++)
                {
                    if (used[column])
                    {
                        var owner = u[matched[column]];
                        for (var k = 0; k < length; k++)
                        {
                            owner[k] = checked(owner[k] + delta[k]);
                            v[column][k] = checked(v[column][k] - delta[k]);
                        }
                    }
                    else if (minvSet[column])
                    {
                        for (var k = 0; k < length; k++) minv[column][k] = checked(minv[column][k] - delta[k]);
                    }
                }
                column0 = column1;
            } while (matched[column0] != 0);

            do
            {
                var column1 = way[column0];
                matched[column0] = matched[column1];
                column0 = column1;
            } while (column0 != 0);
        }

        var result = new int[rows];
        for (var column = 1; column <= columns; column++)
            if (matched[column] != 0) result[matched[column] - 1] = column - 1;
        return result;
    }

    private static long[][] NewVectors(int count, int length)
    {
        var vectors = new long[count][];
        for (var index = 0; index < count; index++) vectors[index] = new long[length];
        return vectors;
    }
}
