using UnityEngine;

/// <summary>
/// The interact trigger over the PaintingBoard's pile of torn pieces. Created at runtime by PaintingBoard;
/// interacting with it enters the desk's focus (the puzzles' FocusingInteract), which starts the puzzles.
/// </summary>
public class PaintingPile : Interactable
{
    private FocusingInteract focus;

    public void Init(FocusingInteract target) => focus = target;

    public override void Interact()
    {
        if (focus != null && !focus.isFocused) focus.Interact();
    }
}
