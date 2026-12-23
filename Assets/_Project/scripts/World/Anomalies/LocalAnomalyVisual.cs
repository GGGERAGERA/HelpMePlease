using UnityEngine;

public sealed class LocalAnomalyVisual : MonoBehaviour
{
    [SerializeField] private LevelAnomalyView view;

    // The controller owns active local zones. Site layouts have no single global anomaly.
    public void Apply(LocalAnomalyData anomaly) => Hide();

    public void Show(LocalAnomalyData anomaly)
        => Show(anomaly,anomaly != null ? anomaly.Presentation : default);

    public void Show(LocalAnomalyData anomaly, LevelMechanicPresentationData presentation)
    {
        if (anomaly == null)
            return;

        view?.ShowLocalAnomaly(presentation);
    }

    public void Hide()
    {
        view?.HideLocalAnomaly();
    }

    public void Clear() => Hide();

    private void OnDisable()
    {
        Clear();
    }
}
