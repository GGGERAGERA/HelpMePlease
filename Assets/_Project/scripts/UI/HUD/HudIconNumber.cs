using System.Globalization;
using TMPro;
using UnityEngine;

public sealed class HudIconNumber : MonoBehaviour
{
    [SerializeField] private TMP_Text valueText;
    private int? formattedValue;
    private string formattedText;

    public void SetValue(int value)
    {
        if (formattedValue != value)
        {
            formattedValue = value;
            formattedText = value.ToString(CultureInfo.InvariantCulture);
        }
        // A reused or rebound label may have been reset independently.
        if (valueText.text != formattedText) valueText.text = formattedText;
    }
}
