using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class RouletteCabinet : MonoBehaviour
{
    public TMP_Text title, wallet, result;
    public Button exit, spin, decrease, increase, smallBet, largeBet, maximumBet;
    public Button[] colours;
    public Image[] selectors;
    public TMP_InputField amount;
    public RouletteWheelGraphic wheel;
    public RectTransform ball;
    public TMP_Text[] numbers;
}
