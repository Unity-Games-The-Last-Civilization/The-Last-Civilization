using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using SDGAdventure.SharedPlayer;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
namespace M7SharedPlayerTests {
 public sealed class Level04RecycleFlowTests {
  private sealed class Counter { public int Value; public void Count<T>(T value){Value++;} }
  const string Path="Assets/_Modules_/02_Levels/Level04/Imported/Scenes/SampleScene.unity";
  static Type T(string n)=>Type.GetType(n+", Assembly-CSharp",true);
  static object Prop(object o,string n)=>o.GetType().GetProperty(n).GetValue(o);
  static object Call(object o,string n,params object[] a)=>o.GetType().GetMethod(n).Invoke(o,a);
  [UnityTest] public IEnumerator BossDeathRecycleProgressCompletionAndTransitions(){
   var background=InputSystem.settings.backgroundBehavior;var editor=InputSystem.settings.editorInputBehaviorInPlayMode;InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;InputSystem.settings.editorInputBehaviorInPlayMode=InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
   var keyboard=InputSystem.AddDevice<Keyboard>();PlayerCursor.BeginSimulation(CursorLockMode.Locked);var previousPerspective=PlayerViewPreference.Mode;PlayerViewPreference.Mode=PlayerViewMode.FirstPerson;var input=PlayerInputService.Instance;var interact=input.Actions.FindAction("Gameplay/Interact");var drop=input.Actions.FindAction("Gameplay/Drop");string oldI=interact.bindings[0].overridePath,oldD=drop.bindings[0].overridePath;object boss=null,coord=null,bag=null;Action death=null;Type rt=null;bool addedQ=false,addedP=false;string[] previousSlots=null;int previousSelection=0;EventInfo completeEvent=null;Delegate completeHandler=null;
   try{
    interact.ApplyBindingOverride(0,"<Keyboard>/n");drop.ApplyBindingOverride(0,"<Keyboard>/m");
    SceneManager.LoadScene("M6_DevelopmentSelection",LoadSceneMode.Single);yield return null;
    Assert.IsFalse(OfficialFrontEndSession.Active);
    coord=T("SDGAdventure.ModuleSystem.ModuleCoordinator").GetProperty("Instance").GetValue(null);
    var launch=new object[]{"level04",null};Assert.IsTrue((bool)Call(coord,"TryLaunch",launch),launch[1]?.ToString());
    yield return null;yield return null;Assert.AreEqual("level04",Prop(coord,"CurrentModuleId"));
    var counter=new Counter();completeEvent=coord.GetType().GetEvent("Completed");var method=typeof(Counter).GetMethod("Count").MakeGenericMethod(T("SDGAdventure.ModuleSystem.ModuleResult"));completeHandler=Delegate.CreateDelegate(completeEvent.EventHandlerType,counter,method);completeEvent.AddEventHandler(coord,completeHandler);
    boss=UnityEngine.Object.FindObjectOfType(T("BossHealth"));var recycle=T("SDGAdventure.Level04.Level04RecycleController").GetProperty("Instance").GetValue(null);var house=UnityEngine.Object.FindObjectOfType(T("RecycleHouse"));Assert.NotNull(recycle);Assert.NotNull(house);
    int deaths=0;death=()=>deaths++;boss.GetType().GetEvent("Died").AddEventHandler(boss,death);int configuredHealth=(int)boss.GetType().GetField("maxHealth").GetValue(boss);Assert.Greater(configuredHealth,0);Assert.AreEqual(configuredHealth,Prop(boss,"CurrentHealth"));Assert.IsFalse((bool)Prop(recycle,"RecycleMode"));
    rt=T("EcoAdventureRuntime");bag=rt.GetProperty("Instance").GetValue(null);var slots=(string[])rt.GetField("quickSlots").GetValue(bag);previousSlots=(string[])slots.Clone();previousSelection=(int)rt.GetField("selectedSlot").GetValue(bag);var has=rt.GetMethod("Has");addedQ=!(bool)has.Invoke(bag,new object[]{"eco_quantum_projector",1});addedP=!(bool)has.Invoke(bag,new object[]{"level04_plasma_gun",1});if(addedQ)rt.GetMethod("AddItem").Invoke(bag,new object[]{"eco_quantum_projector","Q",1});if(addedP)rt.GetMethod("AddItem").Invoke(bag,new object[]{"level04_plasma_gun","P",1});var deathSlots=(string[])slots.Clone();var ammo=rt.GetField("ammoInMagazine").GetValue(bag);var reserve=rt.GetField("reserveAmmo").GetValue(bag);
    for(int i=0;i<configuredHealth;i++)Call(boss,"TakeDamage",1);Call(boss,"TakeDamage",1);Assert.AreEqual(1,deaths);Assert.IsTrue((bool)Prop(recycle,"RecycleMode"));Assert.AreEqual(ammo,rt.GetField("ammoInMagazine").GetValue(bag));Assert.AreEqual(reserve,rt.GetField("reserveAmmo").GetValue(bag));Assert.IsTrue((bool)has.Invoke(bag,new object[]{"eco_quantum_projector",1}));Assert.IsTrue((bool)has.Invoke(bag,new object[]{"level04_plasma_gun",1}));CollectionAssert.AreEqual(deathSlots,(string[])rt.GetField("quickSlots").GetValue(bag));
    var items=UnityEngine.Object.FindObjectsOfType(T("RecycleItem")).Cast<Component>().ToArray();Assert.AreEqual(5,items.Length);Component GetItem(string type)=>items.Single(x=>x.GetType().GetField("itemType").GetValue(x).ToString()==type);
    var tyre=GetItem("Tire");var player=UnityEngine.Object.FindObjectOfType<SharedFirstPersonController>();var cam=Camera.main;var interactor=player.GetComponent<PlayerInteractor>();
    var hud=player.GetComponent<PlayerHudCanvas>();
    var tyreCollider=tyre.GetComponents<Collider>().First(collider=>collider.enabled && !collider.isTrigger);
    if(tyre.TryGetComponent(out Rigidbody tyreBody))tyreBody.isKinematic=true;
    for(int frame=0;frame<10;frame++)
    {
     tyre.transform.position+=cam.transform.position+cam.transform.forward*1.25f-tyreCollider.bounds.center;
     Physics.SyncTransforms();
     yield return null;
     if(interactor.FindTarget() != null && hud.PromptText.ToUpperInvariant().Contains("[N]"))break;
    }
    Assert.NotNull(interactor.FindTarget());StringAssert.Contains("[N]",hud.PromptText.ToUpperInvariant());
    InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.N));InputSystem.Update();yield return null;InputSystem.QueueStateEvent(keyboard,new KeyboardState());InputSystem.Update();yield return null;Assert.AreSame(tyre,Prop(recycle,"Carried"));
    input.SetContext(PlayerInputContext.UI);InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.M));yield return null;Assert.AreSame(tyre,Prop(recycle,"Carried"));InputSystem.QueueStateEvent(keyboard,new KeyboardState());InputSystem.Update();yield return null;input.SetContext(PlayerInputContext.Gameplay);
    InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.M));yield return null;InputSystem.QueueStateEvent(keyboard,new KeyboardState());InputSystem.Update();yield return null;Assert.IsNull(Prop(recycle,"Carried"));Assert.IsTrue((bool)has.Invoke(bag,new object[]{"eco_quantum_projector",1}));Assert.IsTrue((bool)has.Invoke(bag,new object[]{"level04_plasma_gun",1}));
    string[] answers={"Tire","Tire","GlassBottle","Disc","Motherboard"};
    for(int i=0;i<5;i++){
      var item=GetItem(answers[i]);Call(recycle,"Interact",item);yield return null;
      if(i==0){
       var root=((Component)house).GetComponentsInChildren<Transform>(true).Single(x=>x.name=="SubmitPoint");var proxy=root.GetComponents<BoxCollider>().Single(x=>!x.isTrigger);root.position+=(cam.transform.position+cam.transform.forward*1.25f)-proxy.bounds.center;Physics.SyncTransforms();
       Assert.NotNull(interactor.FindTarget(),"Submit point must be targetable through shared raycast");LogAssert.Expect(LogType.Warning,"答案錯誤！物品退回地面。");
       InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.N));InputSystem.Update();InputSystem.QueueStateEvent(keyboard,new KeyboardState());InputSystem.Update();
      } else Call(recycle,"Interact",new object[]{null});
      Assert.AreEqual(i+1,Prop(house,"CompletedQuestions"));Call(recycle,"Interact",new object[]{null});Assert.AreEqual(i+1,Prop(house,"CompletedQuestions"));
      if(i<4)Assert.IsNull(Prop(coord,"LastResult"),"No premature completion");yield return null;
    }
    Assert.NotNull(Prop(coord,"LastResult"));
    Assert.AreEqual(1,counter.Value,"Completion event must occur once");
    Assert.AreEqual(PlayerInputContext.Inactive,input.Context);
    Assert.IsNull(GameObject.Find("Level04CompletionCanvas"));
    var ending=GameObject.Find("Level04 Ending");
    Assert.NotNull(ending);
    var playerPosition=player.transform.position;
    var cameraPosition=cam.transform.position;
    var cameraRotation=cam.transform.rotation;
    var menu=player.GetComponent<PlayerPauseMenu>();
    menu.Pause();
    Assert.AreEqual(PlayerMenuState.Playing,menu.State);
    Assert.IsFalse(Cursor.visible);

    var imageType=Type.GetType("UnityEngine.UI.Image, UnityEngine.UI",true);
    var veil=ending.transform.Find("Black Veil").GetComponent(imageType);
    float fadeStart=Time.realtimeSinceStartup;
    while(((Color)Prop(veil,"color")).a<1f && Time.realtimeSinceStartup-fadeStart<2.5f)
    {
     Assert.IsNull(ending.transform.Find("Ending Credits"));
     Assert.IsNull(ending.transform.Find("Ending Video"));
     Assert.AreEqual(PlayerInputContext.Inactive,input.Context);
     Assert.Less(Vector3.Distance(playerPosition,player.transform.position),.001f);
     Assert.Less(Vector3.Distance(cameraPosition,cam.transform.position),.001f);
     Assert.Less(Quaternion.Angle(cameraRotation,cam.transform.rotation),.01f);
     InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.W,Key.Escape,Key.N));
     yield return null;
    }
    InputSystem.QueueStateEvent(keyboard,new KeyboardState());
    Assert.AreEqual(1f,((Color)Prop(veil,"color")).a);
    Assert.That(Time.realtimeSinceStartup-fadeStart,Is.InRange(1.2f,2.5f));

    var film=Resources.Load<UnityEngine.Video.VideoClip>("Ending/The_Last_Civilization_Ending");
    float returnDeadline=Time.realtimeSinceStartup+45f+(film?(float)film.length:0f);
    bool sawCredits=false;
    while(SceneManager.GetActiveScene().path==Path && Time.realtimeSinceStartup<returnDeadline)
    {
     sawCredits|=ending && ending.transform.Find("Ending Credits");
     Assert.AreEqual(1,counter.Value);
     Assert.IsNull(GameObject.Find("Level04CompletionCanvas"));
     yield return null;
    }
    Assert.IsTrue(sawCredits);
    Assert.AreEqual(OfficialFrontEndSession.ScenePath,SceneManager.GetActiveScene().path);
    Assert.IsNull(Prop(coord,"CurrentModuleId"));
    Assert.AreEqual(1f,Time.timeScale);
    Assert.AreEqual(1,counter.Value);
    Assert.IsEmpty((string)Prop(bag,"CarriedTaskItemText"),"Ending must not retain a ghost task item");
   }finally{if(completeEvent!=null&&coord!=null)completeEvent.RemoveEventHandler(coord,completeHandler);if(bag!=null&&previousSlots!=null){if(addedQ)rt.GetMethod("Consume").Invoke(bag,new object[]{"eco_quantum_projector",1});if(addedP)rt.GetMethod("Consume").Invoke(bag,new object[]{"level04_plasma_gun",1});Array.Copy(previousSlots,(string[])rt.GetField("quickSlots").GetValue(bag),previousSlots.Length);rt.GetField("selectedSlot").SetValue(bag,previousSelection);}if(boss!=null && (UnityEngine.Object)boss)boss.GetType().GetEvent("Died").RemoveEventHandler(boss,death);if(oldI==null)interact.RemoveBindingOverride(0);else interact.ApplyBindingOverride(0,oldI);if(oldD==null)drop.RemoveBindingOverride(0);else drop.ApplyBindingOverride(0,oldD);PlayerViewPreference.Mode=previousPerspective;PlayerCursor.EndSimulation();InputSystem.RemoveDevice(keyboard);InputSystem.settings.backgroundBehavior=background;InputSystem.settings.editorInputBehaviorInPlayMode=editor;Time.timeScale=1f;}
  }
 }
}
