using UnityEngine;

/// <summary>
/// One colour on a palette (Create > Bird Watching > Paint Color). Put it on PaintSwatches, and set it
/// as the Target Color of PaintRegions. Pieces are greyscale images tinted with this colour, so white
/// parts become exactly this colour and the grey shading is kept.
/// </summary>
[CreateAssetMenu(fileName = "NewPaintColor", menuName = "Bird Watching/Paint Color")]
public class PaintColor : ScriptableObject
{
    public Color color = Color.white;
}
