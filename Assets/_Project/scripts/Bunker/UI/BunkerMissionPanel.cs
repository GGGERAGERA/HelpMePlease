using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class BunkerMissionPanel : MonoBehaviour
{
    [SerializeField] private TMP_Text speaker,body;
    [SerializeField] private Button actionButton,leaveButton;
    private MissionProvider provider;
    private MissionService service;
    private MissionDefinition mission;
    public bool IsOpen => gameObject.activeInHierarchy;
    private void Awake() { actionButton.onClick.AddListener(Act); leaveButton.onClick.AddListener(Hide); }
    public void Show(MissionProvider source)
    {
        Unsubscribe(); provider=source; service=MetaProgressionManager.Instance?.Missions;
        mission=provider!=null?provider.GetMission():null;
        if(service==null||provider==null)return;
        if(mission==null||(service.GetState(mission.MissionId)==MissionState.Available&&!service.IsAvailable(mission.MissionId)))
            mission=provider.GetLockedOffer()??mission;
        if(mission==null)return;
        gameObject.SetActive(true); service.Changed+=Refresh;
        LocalizationService.EnsureExists().LanguageChanged += RefreshLanguage; Refresh();
    }
    private static string L(string key) => LocalizationService.EnsureExists().Get(key);
    private static string F(string key, params object[] args) => string.Format(L(key), args);
    private void RefreshLanguage(GameLanguage _) => Refresh();
    private void Refresh()
    {
        if(service==null||mission==null||provider==null) { Hide(); return; }
        speaker.text=L(provider.ProviderName=="OPERATOR"?"mission.ui.operator":provider.ProviderName);
        leaveButton.GetComponentInChildren<TMP_Text>().text=L("mission.ui.leave");
        var state=service.GetState(mission.MissionId);
        string reward=F("mission.ui.gold",mission.Reward.Gold);
        string title=L(mission.Title);
        string completion=string.IsNullOrEmpty(mission.CompletionText)?string.Empty:L(mission.CompletionText)+"\n\n";
        var actionLabel=actionButton.GetComponentInChildren<TMP_Text>();
        if(state==MissionState.Available&&MissionProvider.OfferLocked(mission))
        {
            actionButton.gameObject.SetActive(false); actionButton.interactable=false;
            body.text=L("mission.ui.locked_title")+"\n\n"+F("mission.ui.locked_sector",mission.TargetSectorId);
            return;
        }
        if (state!=MissionState.Completed && !service.IsAvailable(mission.MissionId))
        {
            actionButton.gameObject.SetActive(false); actionButton.interactable=false;
            body.text=title+"\n\n"+LocalizationService.Instance.Get(SurfaceSectorContent.UnavailableStatusKey)+
                "\n\n"+LocalizationService.Instance.Get(SurfaceSectorContent.UnavailableDescriptionKey);
            return;
        }
        actionButton.gameObject.SetActive(state==MissionState.Available||state==MissionState.ReadyToTurnIn);
        actionButton.interactable=state==MissionState.Available||state==MissionState.ReadyToTurnIn;
        if(state==MissionState.Available)
        { body.text=title+"\n\n"+L(mission.OfferText)+"\n\n<size=16>"+L("mission.ui.reward")+"  "+reward+"</size>"; actionLabel.text=L("mission.ui.accept"); }
        else if(state==MissionState.ReadyToTurnIn)
        { body.text=F("mission.ui.completed",title)+"\n\n"+completion+"<color=#6BD9B5>"+L("mission.ui.verified")+"</color>\n"+L("mission.ui.reward")+"  "+reward; actionLabel.text=L("mission.ui.claim"); }
        else if(state==MissionState.Completed)
        { body.text=F("mission.ui.completed",title)+"\n\n"+completion+L("mission.ui.closed"); }
        else
        { body.text=title+"\n"+F("mission.ui.sector",mission.TargetSectorId)+"\n\n"+L(mission.Description)+(state==MissionState.ObjectiveCompleted?"\n\n"+L("mission.ui.extract"):""); }
    }
    private void Act()
    {
        if(service==null||mission==null||provider==null||!provider.CanInteract)return;
        var state=service.GetState(mission.MissionId);
        if(state==MissionState.Available&&!MissionProvider.OfferLocked(mission))service.Accept(mission.MissionId);
        else if(state==MissionState.ReadyToTurnIn)service.Claim(mission.MissionId);
    }
    public void Hide() { gameObject.SetActive(false); }
    private void OnDisable() => Unsubscribe();
    private void Unsubscribe() { if(service!=null)service.Changed-=Refresh; if(LocalizationService.Instance!=null)LocalizationService.Instance.LanguageChanged-=RefreshLanguage; }
}
