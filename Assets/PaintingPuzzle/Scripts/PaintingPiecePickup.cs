using UnityEngine;

/// <summary>
/// A torn scrap of painting lying in the world. Interacting with it adds it to the
/// PaintingPieceInventory under the puzzle id and hides it.
/// </summary>
public class PaintingPiecePickup : Interactable
{
    [Tooltip("Must match the Puzzle Id on the PaintingPuzzle desk.")]
    [SerializeField] private string puzzleId = "TornPainting";
    [Tooltip("How many pieces this pickup counts as.")]
    [SerializeField, Min(1)] private int pieceCount = 1;

    public override void Interact()
    {
        PaintingPieceInventory.Add(puzzleId, pieceCount);
        Debug.Log($"Picked up {pieceCount} piece(s) of '{puzzleId}'. Now holding {PaintingPieceInventory.Count(puzzleId)}.");

        LoseFocus();
        enabled = false;
        gameObject.SetActive(false);
    }
}
