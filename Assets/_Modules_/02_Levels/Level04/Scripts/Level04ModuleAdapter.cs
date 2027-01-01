using System;
using System.Linq;
using SDGAdventure.FrontEnd;
using SDGAdventure.Shared;
using SDGAdventure.ModuleSystem;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace SDGAdventure.Level04 {
 public sealed class Level04ModuleAdapter : MonoBehaviour,IModuleAdapter {
  public const string Id="level04";
  public const string ScenePath="Assets/_Modules_/02_Levels/Level04/Imported/Scenes/SampleScene.unity";
  public string ModuleId=>Id;
  private ModuleCoordinator coordinator;private BossHealth boss;private RecycleHouse house;private Level04RecycleController recycle;
  private SharedFirstPersonController player;
  private PlayerInputService input;private PlayerHudCanvas hud;private PlayerTaskJournal journal;private PlayerPauseMenu menu;private Level04PlayerHealth playerHealth;private Level04CombatHud combatHud;private bool completed,failed;private float previousTimeScale,startTime;private int lastProgress = -1;private bool lastBossDefeated;
  [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
  private static void Register(){if(!ModuleRegistry.TryRegister(new ModuleDefinition(Id,"第四關",ScenePath,typeof(Level04ModuleAdapter)),out string error))Debug.LogError(error);}
  public bool Initialize(ModuleCoordinator owner){
   coordinator=owner;var roots=gameObject.scene.GetRootGameObjects();
   boss=roots.SelectMany(r=>r.GetComponentsInChildren<BossHealth>(true)).SingleOrDefault();house=roots.SelectMany(r=>r.GetComponentsInChildren<RecycleHouse>(true)).SingleOrDefault();
   player=roots.SelectMany(r=>r.GetComponentsInChildren<SharedFirstPersonController>(false)).SingleOrDefault();
   var items=roots.SelectMany(r=>r.GetComponentsInChildren<RecycleItem>(true)).ToArray();
   input=PlayerInputService.Instance;if(!boss||!house||!house.questionText||!player||!input||items.Length!=5||items.Select(i=>i.itemType).Distinct().Count()!=5)return false;
   var camera=player.GetComponentInChildren<Camera>();var anchor=camera?camera.transform.Find("Level04 Carry Anchor"):null;
   hud=player.GetComponent<PlayerHudCanvas>();journal=player.GetComponent<PlayerTaskJournal>();menu=player.GetComponent<PlayerPauseMenu>();playerHealth=player.GetComponent<Level04PlayerHealth>();
   if(!camera||!anchor||!hud||!journal||!menu||!playerHealth)return false;
   recycle=player.gameObject.AddComponent<Level04RecycleController>();
   try{recycle.Configure(boss,house,camera,anchor,items);}catch(Exception e){Debug.LogError("Level04 recycle setup failed: "+e.Message);return false;}
   combatHud=player.gameObject.AddComponent<Level04CombatHud>();combatHud.Initialize(playerHealth,boss,hud);playerHealth.Died+=Fail;
   startTime=Time.time;boss.Died+=UpdateState;house.ProgressChanged+=UpdateState;recycle.Changed+=UpdateState;
   RollingDoorExit.BindLevel(player.transform, visible: () => !ending, topInset: DynamicCompass.BelowHud(TopPanel));
   menu.SetLevelActions(Restart,ReturnToSelection,()=>!failed && !ending);UpdateState();return true;
  }
  private Level04EndingSequence ending;
  private Level04FailureView failureView;
  private RectTransform bossPanel;
  private RectTransform TopPanel()
  {
      if (!bossPanel) bossPanel = GameObject.Find("SDG_Boss_Top_Bar/BossPanel")?.transform as RectTransform;
      return bossPanel;
  }

  private bool CanComplete() => !failed && boss && boss.IsDead && house &&
      house.CompletedQuestions == house.TotalQuestions;

  private bool restoredReceipt;
  private bool restoredCompletedWorld;
  internal void RestoreCompletion()
  {
      if (!CanComplete()) throw new InvalidOperationException("Invalid restored final result.");
      restoredReceipt = true;
  }

  private void Complete()
  {
   if (completed || restoredReceipt || !CanComplete() || !coordinator ||
       SDGSaveProgressRuntimeV1.IsRestoringWorld || SDGSaveProgressRuntimeV1.Arriving ||
       SDGSaveProgressRuntimeV1.HasReceipt(4) ||
       RollingDoorExit.DepartureInProgress || input.Context != PlayerInputContext.Gameplay) return;
   // Older snapshots can restore a finished world with only the permanent completion bit.
   if (restoredCompletedWorld && (SDGSaveProfilesV2.Active.completedMask & (1 << 3)) != 0)
   {
       restoredReceipt = true;
       return;
   }
   if (!ReportCompletion()) return;
   completed = true;
   ending = gameObject.AddComponent<Level04EndingSequence>();
   ending.Begin(player, input, ReturnToOfficialMenu);
  }

  private bool ReportCompletion()
  {
   var result=new ModuleResult{ModuleId=Id,Completed=true,PuzzleAttempts=house.CompletedQuestions,PlaySeconds=Time.time-startTime};
   return coordinator.ReportCompletion(this,result);
  }
  private void Fail(){
   if(ending||failed||!input)return;if(recycle && recycle.Carried)recycle.DropCarried();failed=true;previousTimeScale=Time.timeScale;Time.timeScale=0;input.SetContext(PlayerInputContext.UI);PlayerCursor.LockState=CursorLockMode.None;Cursor.visible=true;
   failureView=gameObject.AddComponent<Level04FailureView>();
   failureView.Show(ReturnToOfficialMenu,RetryFromDeath,"你已死亡");
  }
  private void UpdateState(){
   if(!boss||!house||!recycle||!hud||!journal||!input)return;
   if ((SDGSaveProgressRuntimeV1.IsRestoringWorld || SDGSaveProgressRuntimeV1.Arriving) && CanComplete())
       restoredCompletedWorld = true;
   if(lastProgress==house.CompletedQuestions && lastBossDefeated==boss.IsDead)return;
   lastProgress=house.CompletedQuestions;
   lastBossDefeated=boss.IsDead;
   journal.SetTasks(new[]{new PlayerTaskItem("level04_boss","擊敗 Boss",boss.IsDead?"Boss 已擊敗。":"使用武器擊敗 Boss。",boss.IsDead),new PlayerTaskItem("level04_recycle","資源循環",$"完成回收題目 {house.CompletedQuestions}/{house.TotalQuestions}。",house.CompletedQuestions==house.TotalQuestions)});
  }
  private void Update()
  {
   if (!completed && !failed && recycle && recycle.RecycleMode)
   {
       UpdateState();
       // RecycleHouse fires before the controller releases the last item. Finish
       // on a gameplay frame after the controller has released the final item.
       Complete();
   }
  }
  private void Restart(){if(coordinator&&!coordinator.RestartCurrent(out string error))Debug.LogError(error);}
  private void ReturnToSelection(){if(coordinator&&!coordinator.ReturnToSelection(out string error))Debug.LogError(error);}
  private bool RetryFromDeath()
  {
   if (!coordinator) return false;
   if (coordinator.RestartCurrent(out string error)) return true;
   Debug.LogError(error);
   return false;
  }
  private bool ReturnToOfficialMenu()
  {
   if (!coordinator) return false;
   if (OfficialFrontEndSession.Active)
   {
    if (coordinator.ReturnToSelection(out string error)) return true;
    Debug.LogError(error);
    return false;
   }

   // Direct and development launches also end at the official menu.
   string destination = OfficialFrontEndSession.ScenePath;
   if (!Application.CanStreamedLevelBeLoaded(destination))
   {
    Debug.LogError("Main menu scene is not enabled in Build Settings: " + destination);
    return false;
   }
   SceneManager.LoadScene(destination, LoadSceneMode.Single);
   return true;
  }
  public void Shutdown(){if(failureView)failureView.Close();if(playerHealth)playerHealth.Died-=Fail;if(combatHud)Destroy(combatHud);if(boss)boss.Died-=UpdateState;if(house)house.ProgressChanged-=UpdateState;if(recycle){recycle.Changed-=UpdateState;recycle.Shutdown();Destroy(recycle);}if(failed)Time.timeScale=previousTimeScale;lastProgress=-1;coordinator=null;boss=null;house=null;recycle=null;}
  private void OnDestroy()=>Shutdown();
 }
}
