using System;
using System.Collections.Generic;

/// <summary>
/// Counts the torn painting pieces the player has picked up, per puzzle id.
/// Static so it needs no scene setup. Not saved between sessions yet.
/// </summary>
public static class PaintingPieceInventory
{
    private static readonly Dictionary<string, int> counts = new Dictionary<string, int>();

    public static event Action<string, int> Changed;

    public static int Count(string puzzleId)
    {
        return puzzleId != null && counts.TryGetValue(puzzleId, out int count) ? count : 0;
    }

    public static bool Has(string puzzleId, int amount) => Count(puzzleId) >= amount;

    public static void Add(string puzzleId, int amount = 1)
    {
        if (string.IsNullOrEmpty(puzzleId) || amount <= 0) return;
        counts[puzzleId] = Count(puzzleId) + amount;
        Changed?.Invoke(puzzleId, counts[puzzleId]);
    }

    /// <summary>Removes up to amount pieces. Returns how many were removed.</summary>
    public static int Take(string puzzleId, int amount)
    {
        int have = Count(puzzleId);
        int taken = Math.Min(have, Math.Max(0, amount));
        if (taken == 0) return 0;
        counts[puzzleId] = have - taken;
        Changed?.Invoke(puzzleId, counts[puzzleId]);
        return taken;
    }

    public static void Clear() => counts.Clear();
}
