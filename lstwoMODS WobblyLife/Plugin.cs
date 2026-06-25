using BepInEx;
using UnityEngine;
using System.Collections.Generic;
using MikysMods.UI.TabMenus;
using System.Reflection;
using System.Collections;
using System;
using BepInEx.Logging;
using MikysMods.CustomItems;
using BepInEx.Configuration;
using System.Linq;
using HawkNetworking;
using MikysMods.Hacks.JobManager;
using lstwoMODS_Core.UI.TabMenus;
using Steamworks;
using UnityEngine.SceneManagement;

namespace MikysMods;

[BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
public class Plugin : BaseUnityPlugin
{
    // QUICK ACCESS
    public const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        
    public static ManualLogSource LogSource { get => Instance.Logger; }
    public static ConfigFile ConfigFile { get => Instance.Config; }
    public static AssetBundle AssetBundle { get; private set; }

    // INSTANCES
    public static Plugin Instance { get; private set; }

    // TABS (MikysMods themed layout)
    public static PlayerBasedHacksTab PlayersTab { get; private set; }   // player-targeted mods (dropdown)
    public static HacksTab WorldTab { get; private set; }
    public static HacksTab TravelTab { get; private set; }
    public static HacksTab ProgressionTab { get; private set; }
    public static HacksTab VehiclesTab { get; private set; }
    public static HacksTab ChaosTab { get; private set; }
    public static HacksTab VisualTab { get; private set; }
    public static HacksTab SandboxTab { get; private set; }
    public static PropSpawnerTab PropSpawnerTab { get; private set; }
    public static CustomItemsTab CustomItemsTab { get; private set; }

    public static List<CustomItemPack> CustomItemPacks { get; private set; } = new();

    private void Awake()
    {
        Instance = this;

        GameInstance.onAssignedPlayerCharacter += (character) =>
        {
            if(!HawkNetworkManager.DefaultInstance.IsOffline())
            {
                StartCoroutine(NameEasterEggThingy(character));
            }
        };

        GameInstance.onSceneLoaded += (scene) =>
        {
            if (scene != LoadScene.MainMenu || lstwoMODS_Core.Plugin.UiBase == null)
            {
                return;
            }
                
            lstwoMODS_Core.Plugin.UiBase.Enabled = false;
        };

        SceneManager.sceneLoaded += (scene, loadMode) =>
        {
            if (scene.name is "MainMenu" or "LoadingScene" && loadMode != LoadSceneMode.Single)
            {
                return;
            }
                
            try
            {
                if (SteamClient.IsValid && !string.IsNullOrEmpty(SteamClient.SteamId.ToString()) &&
                    SteamClient.AppId == 1211020)
                {
                    return;
                }

                var obj = AssetBundle.LoadAsset<GameObject>("PiracyScreenCanvas");
                var newObj = Instantiate(obj);
                DontDestroyOnLoad(newObj);

                StartCoroutine(PiracyScreenRoutine());
            }
            catch (Exception ex)
            {
                Debug.LogError(ex);
                var obj = AssetBundle.LoadAsset<GameObject>("PiracyScreenCanvas");
                var newObj = Instantiate(obj);
                DontDestroyOnLoad(newObj);
            }
        };

        lstwoMODS_Core.Plugin.OnUIToggle += (toggle) =>
        {
            var localPlayers = GameInstance.Instance.GetLocalPlayerControllers();

            foreach (var inputManager in localPlayers.Select(localPlayer => localPlayer.GetPlayerControllerInputManager()))
            {
                if (toggle)
                {
                    inputManager.DisableGameplayCameraInput(this);
                    inputManager.DisableGameplayInput(this);
                    inputManager.DisableInteratorInput(this);
                    inputManager.DisablePlayerTransformInput(this);
                    inputManager.DisableUIInput(this);

                    return;
                }
                
                inputManager.EnableGameplayCameraInput(this);
                inputManager.EnableGameplayInput(this);
                inputManager.EnableInteratorInput(this);
                inputManager.EnablePlayerTransformInput(this);
                inputManager.EnableUIInput(this);
            }
        };

        lstwoMODS_Core.Plugin.UIConditions.Add(() => GameInstance.InstanceExists && GameInstance.Instance.GetGamemode());

        AssetBundle = AssetUtils.LoadFromEmbeddedResources("MikysMods.Resources.lstwomods.wobblylife.bundle");

        // Tab creation order = display order in the menu (BaseTab self-registers).
        PlayersTab = new(AssetBundle.LoadAsset<Sprite>("PlayerModsIcon"), "Players");
        WorldTab = new(AssetBundle.LoadAsset<Sprite>("ServerModsIcon"), "World");
        TravelTab = new(AssetBundle.LoadAsset<Sprite>("ClientModsIcon"), "Travel");
        ProgressionTab = new(AssetBundle.LoadAsset<Sprite>("SaveModsIcon"), "Progression");
        VehiclesTab = new(AssetBundle.LoadAsset<Sprite>("VehicleModsIcon"), "Vehicles");
        ChaosTab = new(AssetBundle.LoadAsset<Sprite>("ExtraModsIcon"), "Chaos");
        VisualTab = new(AssetBundle.LoadAsset<Sprite>("ClientModsIcon"), "Visual");
        SandboxTab = new(AssetBundle.LoadAsset<Sprite>("ExtraModsIcon"), "Sandbox");
        PropSpawnerTab = new(AssetBundle.LoadAsset<Sprite>("PropSpawnerIcon"));
        CustomItemsTab = new(AssetBundle.LoadAsset<Sprite>("CustomItemsIcon"));

        Logger.LogInfo($"Plugin {PluginInfo.PLUGIN_GUID} is loaded!");
    }

    private void Start()
    {
        InitMods();
    }

    private static IEnumerator NameEasterEggThingy(PlayerCharacter character)
    {
        yield return null;
        var component = character.gameObject.GetComponentInChildren<CharacterNameTag>().gameObject.AddComponent<NameEasterEgg>();
        component.playerParent = character.GetPlayerController();
    }

    public static void InitMods()
    {
        _StartCoroutine(CustomItemsTab.InitCustomItems());
        WobblyServerUtilCompat.Init();

        InitChildClasses<BaseJobManager>();
    }

    public static void InitChildClasses<T>()
    {
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();
        var types = new List<Type>();

        foreach (var assembly in assemblies)
        {
            try
            {
                types.AddRange(assembly.GetTypes());
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"Error getting types from assembly '{assembly.FullName}': {ex.Message} {ex.StackTrace}");
            }
        }

        foreach (var type in types)
        {
            try
            {
                if (type.IsSubclassOf(typeof(T)) && !type.IsAbstract)
                {
                    Activator.CreateInstance(type);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"Error evaluating / initializing type '{type.FullName}': {ex.Message} {ex.StackTrace}");
            }
        }
    }

    public static Coroutine _StartCoroutine(IEnumerator routine)
    {
        return Instance.StartCoroutine(routine);
    }

    public static void _StopCoroutine(Coroutine routine)
    {
        Instance.StopCoroutine(routine);
    }

    public static IEnumerator PiracyScreenRoutine()
    {
        yield return new WaitForSecondsRealtime(5f);
        Application.Quit();
    }
}