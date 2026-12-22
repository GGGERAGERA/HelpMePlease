using TMPro;
using UnityEngine;
using UnityEngine.UI;

// References live on the prefab so instantiation remaps the entire play surface.
public sealed class PinballCabinet : MonoBehaviour
{
    public RectTransform playfield;
    public TMP_Text title, wallet, score, best, instructions;
    public Button exit, left, right, launch;
    public Image[] lives;
    public Sprite ball;
}
