using UnityEngine;

[CreateAssetMenu(fileName = "LevelData", menuName = "Game/LevelData")]
public class LevelData : ScriptableObject
{
    [Tooltip("XP costs before the geometric progression begins. One entry per level.")]
    [Min(1)] public int[] openingThresholds = System.Array.Empty<int>();

    public int RequiredExperience(int level)
    {
        int index = Mathf.Max(0, level - 1);
        if (index < openingThresholds.Length) return Mathf.Max(1, openingThresholds[index]);
        return Mathf.FloorToInt(baseExpToNextLevel * Mathf.Pow(expGrowth, index - openingThresholds.Length));
    }

    public int baseExpToNextLevel = 100; // Базовое количество опыта для следующего уровня
    public float expGrowth = 1.2f; // Коэффициент роста опыта для каждого следующего уровня
    public int maxLevel = 10; // Максимальный уровень

}
