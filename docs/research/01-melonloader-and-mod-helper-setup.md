# 01 — MelonLoader + BTD6 Mod Helper: setup and build

Research date: 2026-12-19. Local game: Steam BTD6, build id 27219645, likely v58.2, Unity 6000.3.28f1, IL2CPP.

Pinned sources used throughout:

- MelonLoader `v0.7.4` tag = commit `2ec92923372e27d342836229b7a838506840b28c` (released 2026-12-19, the day of this research), and `v0.7.3` (released 2026-05-14). https://github.com/LavaGang/MelonLoader/releases
- BTD Mod Helper `3.6.15` tag = commit `ae09fb307a2124266fc323dd605934d0c1d8486b` (released 2026-12-13); `master` at `1ba9e4efa0f9563760db9d2cedbff857c5dea664` (2026-12-16). https://github.com/gurrenm3/BTD-Mod-Helper
- Official mod template: `doombubbles/btd6-template-mod`, `main` at `a0f82b2c77c2f84b4409e4b69a9cd22b700c65a5`. This is the zip that Mod Helper's in-game "Create Mod" button downloads (`TemplateMod.cs`: `https://github.com/doombubbles/btd6-template-mod/archive/refs/heads/main.zip`, in `BloonsTD6 Mod Helper/Api/Internal/TemplateMod.cs`).

Game facts I checked on this machine, read-only: `BloonsTD6_Data/il2cpp_data/Metadata/global-metadata.dat` starts with magic `0xFAB11BAF`, metadata version `39` (0x27). The game folder has `BloonsTD6.exe`, `GameAssembly.dll`, `UnityPlayer.dll`, `baselib.dll`, `D3D12/` and `Cleaner/`. It has no `MelonLoader/`, `Mods/` or proxy DLL.

---

## 1. Which MelonLoader version to use

### 1.1 Releases (GitHub API, `repos/LavaGang/MelonLoader/releases`)

| Tag | Published | Windows x64 asset | Size (bytes) | Proxy DLL in zip |
|---|---|---|---|---|
| v0.7.4 | 2026-12-19 | `MelonLoader.x64.zip` → https://github.com/LavaGang/MelonLoader/releases/download/v0.7.4/MelonLoader.x64.zip | 25,090,034 | `winhttp.dll` |
| v0.7.3 | 2026-05-14 | `MelonLoader.x64.zip` → https://github.com/LavaGang/MelonLoader/releases/download/v0.7.3/MelonLoader.x64.zip | 20,155,622 | `version.dll` |
| v0.7.2 | 2026-03-03 | `MelonLoader.x64.zip` | 17,710,480 | `version.dll` |
| v0.7.1 | 2025-06-21 | `MelonLoader.x64.zip` | 11,167,897 | `version.dll` |

Every release also ships `MelonLoader.Installer.exe`, `MelonLoader.x86.zip` and Linux/macOS zips. v0.7.4 adds `MelonLoader.arm64.zip`.

How I got the proxy name:
- v0.7.3: `MelonLoader.Bootstrap/MelonLoader.Bootstrap.csproj@v0.7.3` line 120 is `<Move SourceFiles="$(PublishDir)$(TargetName).dll" DestinationFiles="$(MLOutDir)/version.dll" .../>`.
- v0.7.4: `Directory.Build.props@v0.7.4` sets `<ProxyFileName>winhttp</ProxyFileName>` for `win-*` RIDs, and the Bootstrap csproj moves the output to `$(MLOutDir)/$(ProxyFileName).dll`. The v0.7.4 release notes say: "Changed default proxy on Windows from `version.dll` to `winhttp.dll`".
- The zip layout comes from `.github/workflows/upload_github.yml@v0.7.4`: the CI artifact `Output/Release/win-x64` is zipped from its root (`zip -r ../MelonLoader.x64.zip ./`). So the zip root holds the proxy DLL and a `MelonLoader/` folder. UNCONFIRMED: I did not download the zip to list its entries (no downloads allowed on this task).
- The README is stale. Even at tag v0.7.4, "HOW TO MANUALLY USE MELONLOADER" says "Extract version.dll & dobby.dll…" (`README.md@v0.7.4`). In 0.7.x, dobby is statically linked into the bootstrap (`<NativeLibrary Include="Deps/$(RuntimeIdentifier)/$(LibPrefix)dobby$(LibExt)" />` in the Bootstrap csproj), so I expect no separate `dobby.dll`. That is an inference: UNCONFIRMED.

### 1.2 What BTD Mod Helper says (the signals conflict)

1. **Install Guide** (`Wiki/Install-Guide.md`, last changed 2026-05-29): "The current recommended MelonLoader version is **0.7.2**." https://gurrenm3.github.io/BTD-Mod-Helper/wiki/Install-Guide#recommended-version
2. **Thunderstore template** (`Wiki/Thunderstore.md`): `[package.dependencies] LavaGang-MelonLoader = "0.7.3"`, documented as a *minimum*.
3. **Remote "unstable" list** (`modders.json` on master): `"unstableMelonLoaderVersions": ["0.6.2", "0.7.1"]`. On the main menu Mod Helper shows an "Unstable MelonLoader Version" popup for these versions (`MelonMain.cs` `OnMainMenu`, list loaded in `Api/Internal/ModHelperGithub.cs`).
4. **Updater Plugin remote message** (`messages.json` on master, last commit `dff617f657`, 2025-09-24). When `UnityVersionMin: "6000.0.58f1"`, `GameVersionMin: "58.2"` and `MelonLoaderVersionMax: "0.7.2-ci.2332"` all match, it shows "BTD6 has just updated to a new Unity Version that does not work with MelonLoader 0.7.1 or below, so the game is about to crash". It is evaluated in `UpdaterPlugin/Message.cs` with SemVer comparisons. Net effect: on game ≥ 58.2 with Unity ≥ 6000.0.58, ML ≤ 0.7.2-ci.2332 is flagged as crashing, and stable 0.7.2 is above that bound. (UNCONFIRMED why `GameVersionMin` was set to 58.2 back in 2025-09. It may have been a placeholder.)
5. **Field reports on BTD6 + Unity 6000.3**, from MelonLoader issue #1159 "Newer Unity 6000.x.x Builds failing to load correctly" (https://github.com/LavaGang/MelonLoader/issues/1159), comment by `Elitarnyles` on 2026-10-07:
   - BTD6 v57 moved from Unity 6000.0.58f2 to Unity 6000.3.23f1 on 2026-10-06 (Steam build 25664134).
   - With MelonLoader v0.7.3 and Mod Helper 3.6.9, "the game loads and is playable; it crashes intermittently, and how often depends on the mods installed".
   - The crashes are access violations (`0xc0000005` in `GameAssembly.dll` during IL2CPP's liveness walk on scene loads, and in `coreclr.dll`).
   - Heavy per-frame Il2CppInterop calls from one mod raised the crash rate.
   - Logged symptoms: `Game Version: UNKNOWN` (`EndOfStreamException` in `UnityInformationHandler.ReadGameInfo`), and a `Class::GetDefaultFieldValue` signature miss with a method-traversal fallback.
6. Mod Helper issue #375 (game 58.0, Mod Helper 3.6.12) reports "MelonLoader Version 7.3", meaning 0.7.3. https://github.com/gurrenm3/BTD-Mod-Helper/issues/375

### 1.3 What v0.7.4 changes that matters for Unity 6000.3 / BTD6

From the v0.7.4 release notes (https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.4):
- "Fixed an issue with Il2CppInterop Class::GetFieldDefaultValue Hook on newer Unity 6000.x builds". This matches the signature miss reported for BTD6 on 0.7.3.
- "Fixed an issue with Unity on Windows calling CloseHandle on Thread Cleanup resulting in crashes" (PR #1248, https://github.com/LavaGang/MelonLoader/pull/1248). The bootstrap's console `CloseHandle` hook used to enter managed code on any thread exit and could fail-fast with `0xC0000602`, often with nothing in `Latest.log`. The bug surfaced after the bootstrap moved to .NET 10 NativeAOT. Because our mod creates threads, this fix matters to us.
- "Updated `Il2CppInterop` to `1.6.0-ci.1191`" (0.7.3 shipped `1.5.1-ci.845`; see `Directory.Build.props` at each tag).
- "Bumped Bootstrap .NET version to 10". Mods still run on the `net6` managed runtime: `<DotNetTarget>net6</DotNetTarget>` in `Directory.Build.props@v0.7.4`, and `MelonEnvironment.OurRuntimeName == "net6"`.
- Automatic Cpp2IL nightly for newer metadata (see §2). BTD6 is not affected, because its metadata is v39.
- Default proxy is now `winhttp.dll`.

### 1.4 Recommendation for btd6-mcp

- **Primary target: MelonLoader 0.7.3.** BTD6 players have used it on Unity 6000.3 (v57 and later). It is the Thunderstore minimum, and Mod Helper's updater does not flag it. Expect occasional native crashes on scene loads, which are an upstream issue.
- **Test 0.7.4 early.** Its fixes target exactly the observed failure modes: the Unity 6000.x GetFieldDefaultValue hook and thread-cleanup crashes. It is one day old, though, and Mod Helper has not endorsed it yet. If it works, prefer it.
- **Avoid 0.7.1, 0.6.2** (on Mod Helper's unstable list) and **anything ≤ 0.7.2-ci.2332** (flagged by the updater message).
- In our install docs, tell users to check the Install Guide's "Recommended Version" anchor, because it changes over time.

---

## 2. Manual install and what happens on first launch

### 2.1 Manual install (Windows x64)

From README "HOW TO MANUALLY USE MELONLOADER" (`README.md@v0.7.4`), corrected for the proxy rename:

1. Close the game.
2. Requirements: README "Il2Cpp Games: .NET 6.0 Desktop Runtime. On Windows, the .NET 6.0 Desktop Runtime will be installed automatically". Mod Helper's Install Guide still tells users to install the .NET 6 desktop runtime manually, and warns that `Internal Failure / il2cpp_init_detour` means it is missing. v0.7.3 added "Portable .NET Runtime Fallback", and v0.7.4 "Changed Portable Dotnet Handling to download from official Microsoft Sources". In those versions MelonLoader can fetch a portable runtime into `<GAME>/dotnet` or `<GAME>/MelonLoader/Dependencies/dotnet` (v0.7.3 notes, PR #1062).
3. Extract `MelonLoader.x64.zip` into `J:\SteamLibrary\steamapps\common\BloonsTD6\`. You get:
   - `winhttp.dll` (v0.7.4) or `version.dll` (v0.7.3) next to `BloonsTD6.exe`.
   - `MelonLoader\` containing `net6\` (MelonLoader.dll, 0Harmony.dll, Il2CppInterop.Runtime.dll, Newtonsoft.Json.dll, UnityEngine.Il2CppAssetBundleManager.dll, …) and `Dependencies\` (Il2CppAssemblyGenerator, SupportModules, …).
4. Uninstall: delete the proxy DLL and the `MelonLoader\` folder. For a full uninstall also delete `Plugins\`, `Mods\` and `UserData\` (README). For Mod Helper, also delete `BTD6ModHelper\` and `Disabled Mods\` (Install Guide "Uninstalling"). Note that the Install Guide still says `version.dll`. On 0.7.4, delete `winhttp.dll` instead.

The proxy rename has a practical consequence. Moving from 0.7.3 to 0.7.4 by extracting over the old install leaves a stale `version.dll` next to the new `winhttp.dll`. Remove the old proxy first, as README "UPDATE / RE-INSTALL" says (uninstall, then install). UNCONFIRMED: what happens if both proxies are present.

### 2.2 First launch: Il2Cpp assembly generation

Source: `Dependencies/Il2CppAssemblyGenerator/Core.cs@v0.7.4` and `Packages/Cpp2IL.cs@v0.7.4`.

1. Unless `--melonloader.agfoffline` is set, the generator contacts the RemoteAPI (`RemoteAPI.Contact()`), which can force a dumper version or a deobfuscation regex.
2. It sets up these packages under `MelonEnvironment.Il2CppAssemblyGeneratorDirectory` = `<GAME>/MelonLoader/Dependencies/Il2CppAssemblyGenerator`:
   - **Cpp2IL**: default `_latestVersion = "2022.1.0-pre-release.21"`, downloaded from `https://github.com/SamboyCoding/Cpp2IL/releases/download/{Version}/Cpp2IL-{Version}-{ReleaseName}`.
   - **Il2CppInterop** (the generator).
   - **UnityDependencies**: `https://github.com/LavaGang/MelonLoader.UnityDependencies/releases/download/{Version}/Managed.zip`.
   - DeobfuscationMap and DeobfuscationRegex.
   - **First launch needs internet.**
3. Nightly selection (v0.7.4): if the `global-metadata.dat` header version is greater than `LatestReleaseMaxMetadataVersion = 106`, it uses the Cpp2IL nightly `2022.1.0-pre-release.22` from `nightly.link` (`GameNeedsNewerMetadataSupport()`). BTD6's header reads **39**, so BTD6 uses the normal release Cpp2IL.
4. It hashes `GameAssembly.dll` (SHA-512) and regenerates when the hash differs from `Config.Values.GameAssemblyHash`, or when `--melonloader.agfregenerate` is set. **Every BTD6 update therefore triggers regeneration on the next launch.**
5. It runs Cpp2IL, then Il2CppInterop, and writes the proxy assemblies to **`MelonEnvironment.Il2CppAssembliesDirectory` = `<GAME>/MelonLoader/Il2CppAssemblies`** (`MelonEnvironment.cs` line 54). Examples: `Assembly-CSharp.dll`, `Il2Cppmscorlib.dll`, `Il2CppNinjaKiwi.Common.dll`, `UnityEngine.CoreModule.dll`. Then it saves the hash. `--cpp2il.keepoutput` (new in 0.7.4) keeps the Cpp2IL output.
6. Mod Helper's Install Guide says first launch "will spend some time generating the files it needs and also a new Mods folder". MelonLoader creates `Mods/`, `Plugins/`, `UserData/` and `UserLibs/` under `MelonBaseDirectory` (`MelonEnvironment.cs` lines 33-36).

Other useful paths and options:
- Loader config: `<GAME>/UserData/Loader.cfg` (README "CONFIG").
- Logs: `<GAME>/MelonLoader/Latest.log`, with rotation in `MelonLoader/Logs` (`MelonEnvironment.MelonLoaderLogsDirectory`; `Latest.log` is referenced in PR #1248).
- Launch options (README): `--melonloader.debug`, `--melonloader.hideconsole`, `--melonloader.agfregenerate`, `--melonloader.agfoffline`, `--no-mods`.

---

## 3. BTD Mod Helper

### 3.1 Latest release

- **3.6.15**, published 2026-12-13T22:28:06Z. https://github.com/gurrenm3/BTD-Mod-Helper/releases/tag/3.6.15
  - Assets: `Btd6ModHelper.dll` (9,100,288 B), `Btd6ModHelper.xml` (1,029,113 B, IDE docs), `UpdaterPlugin.dll` (72,704 B).
  - Direct link: https://github.com/gurrenm3/BTD-Mod-Helper/releases/latest/download/Btd6ModHelper.dll
- **Compatibility:** `ModHelper.cs@3.6.15` has `internal const string WorksOnVersion = "58.2";`. The 3.6.13 tag had `"58.3"`, a typo fixed in 3.6.14: "Fixed a typo in the mod helper data WorksOnVersion". Changelog: 3.6.12 "Fixed the Mod Browser UI for v58"; 3.6.13 "Updated for BTD6 v58.1". `doombubbles/btd6-ci-dependencies` has the commit "Update for v58.2" (2026-12-12). **Conclusion: 3.6.15 targets v58.2.**
- **Install:** put `Btd6ModHelper.dll` into `<GAME>/Mods/` and do not rename it (Install Guide). On success a "Mods" button appears at the bottom right of the main menu.
- Mod Helper downloads and manages `UpdaterPlugin.dll` itself; it lives in `Plugins/` (CHANGELOG: "Mod Helper will automatically manage the download and installation of the Updater Plugin"). The updater also auto-updates mods that have GitHub ModHelperData at startup (`UpdaterPlugin/UpdaterPlugin.cs` `OnPreModsLoaded`).
- Folders Mod Helper creates:
  - `ModHelper.ModHelperDirectory` = `<GAME>/BTD6ModHelper` for the normal build, or `UserData/BTD6ModHelper` for the Thunderstore "Lite" build (`#if RELEASELITE`). It contains `Mod Settings/`, `Old Mods/`, `Data/` and `Replaced/`.
  - `Disabled Mods/` = `<GAME>/Disabled Mods` (`ModHelper.cs`).

### 3.2 Building a Mod Helper mod

#### Template files (`doombubbles/btd6-template-mod@a0f82b2`)

`TemplateMod.csproj` (verbatim):
```xml
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <TargetFramework>net6.0</TargetFramework>
        <RootNamespace>TemplateMod</RootNamespace>
        <Configurations>Debug;Release</Configurations>
        <Nullable>enable</Nullable>
        <AssemblyName>TemplateMod</AssemblyName>
        <LangVersion>preview</LangVersion>
        <Optimize>False</Optimize>
        <DebugType>embedded</DebugType>
    </PropertyGroup>
    <ItemGroup>
        <Content Include=".github\workflows\build.yml" />
    </ItemGroup>
    <Import Project="..\btd6.targets" />
</Project>
```

`TemplateMod.cs`:
```csharp
global using BTD_Mod_Helper.Extensions;
using MelonLoader;
using BTD_Mod_Helper;
using TemplateMod;

[assembly: MelonInfo(typeof(TemplateMod.TemplateMod), ModHelperData.Name, ModHelperData.Version, ModHelperData.RepoOwner)]
[assembly: MelonGame("Ninja Kiwi", "BloonsTD6")]
[assembly: MelonGame("Ninja Kiwi", "BloonsTD6-Epic")]

namespace TemplateMod;

public class TemplateMod : BloonsTD6Mod
{
    public override void OnApplicationStart()
    {
        ModHelper.Msg<TemplateMod>("TemplateMod loaded!");
    }
}
```

`ModHelperData.cs`: a `public static class ModHelperData` with `const string` fields. Mod Helper parses these fields with regexes from the source (`Api/Data/ModHelperData.Shared.cs`) to show the mod in the Mod Browser. Supported fields: `WorksOnVersion`, `Version`, `Name`, `Description`, `RepoOwner`, `RepoName`, `Icon`, `DllName`, `ZipName`, `Author`, `SubPath`, `SquareIcon`, `Dependencies`, `Plugin`, and others. The template has `WorksOnVersion = "55.0"`, which is stale; we should set `"58.2"`.

The template also ships `TemplateMod.sln`, `.github/workflows/build.yml`, `thunderstore.toml`, `CHANGELOG.md`, `Icon.png` and `Properties/launchSettings.json`. Launch profiles:
- `BloonsTD6`: args `moddingDev`.
- `BloonsTD6 (ML Debug)`: `moddingDev --melonloader.debug`.
- `Only This Mod`: `--modhelper.only='$(ProjectName);$(Dependencies)'`.
- `Tests`: `-batchmode --modhelper.offline --modhelper.only=... --modhelper.noaudio --modhelper.run -q test mod $(ProjectName)`.

#### `btd6.targets` (`BloonsTD6 Mod Helper/btd6.targets`, master)

Mod Helper writes this file into the Mod Sources folder on every game start. The default folder is `Documents/BTD6 Mod Sources`, set by `MelonMain.ModSourcesFolder` in `MelonMain.Settings.cs`. The file is embedded in `Btd6ModHelper.dll` (wiki `Using-btd6.targets.md`). A mod's csproj must sit in a folder *directly inside* Mod Sources so that `..\btd6.targets` resolves.

What it does:
- Properties:
  - `BloonsTD6`: default `C:\Program Files (x86)\Steam\steamapps\common\BloonsTD6`; Mod Helper fills in the real path when it regenerates the file.
  - `Il2CppAssemblies = $(BloonsTD6)\MelonLoader\Il2CppAssemblies`
  - `ManagedFolder = $(BloonsTD6)\MelonLoader\net6`
  - `OutputFolder = Mods`
  - `PlatformTarget = x64`
  - `RunCommand = $(BloonsTD6)\BloonsTD6.exe`
  - `AppendTargetFrameworkToOutputPath = false`
- References (all `Private="false"`):
  - From MelonLoader: `MelonLoader\net6\MelonLoader.dll`, `0Harmony.dll`.
  - About 35 Il2Cpp assemblies, including `Assembly-CSharp`, `Il2Cppmscorlib`, `Il2CppSystem(.Core)`, `Il2CppNinjaKiwi.Common/GUTS/LiNK/LiNK.Client/Localization`, `Unity.InputSystem`, `Unity.TextMeshPro`, `UnityEngine.CoreModule`, `UnityEngine.UI`, `UnityEngine.ImageConversionModule`, `UnityEngine.ScreenCaptureModule`, `Il2CppNewtonsoft.Json` and `Unity.RenderPipelines.Universal.Runtime`.
  - From `$(ManagedFolder)`: `UnityEngine.Il2CppAssetBundleManager`, `UnityEngine.Il2CppImageConversionManager`, `Newtonsoft.Json` and `Il2CppInterop.Runtime`.
  - Mod Helper itself: `$(BloonsTD6)\Mods\**\Btd6ModHelper.dll`, unless `DontReferenceModHelper=true`.
- Auto-embeds `*.png/jpg/wav/.../bundle/bytes`, `ModHelperData.json/txt` and `Localization/**/*.json`. Turn this off with `<AutoEmbed>false</AutoEmbed>`.
- NuGet packages:
  - `Btd6ModHelper.SourceGenerators` 1.1.1 generates the `ModResources` class and keeps `.github/workflows/build.yml` in sync. Opt out with `<ModHelperSourceGenerators>false</ModHelperSourceGenerators>` or `<GenerateActionsWorkflow>false</GenerateActionsWorkflow>`.
  - `Btd6ModHelper.MSBuildTasks` 1.0.0.
- Post-build `MoveDllToMods` copies the DLL to `$(BloonsTD6)\Mods\$(ProjectName).dll`. It first moves the old copy to `BTD6ModHelper\Old Mods\`, so building works even while the game is running. A restart is still needed to load the new code.
- **`<IncludeLibs>Lib1;Lib2</IncludeLibs>`**: in Debug builds the named DLLs are copied to `<GAME>\UserLibs`. In Release builds ILRepack (`ILRepack.Lib.MSBuild.Task` 2.0.29) merges them into the mod DLL. This is how btd6-mcp would ship any NuGet dependency (for example a JSON library; see §4.4).

#### btd6-mcp repo implications

- Our repo will not live in `Documents/BTD6 Mod Sources`. Options:
  - (a) Set `<BloonsTD6>J:\SteamLibrary\steamapps\common\BloonsTD6</BloonsTD6>` in a git-ignored `Directory.Build.props` or `*.user` file, and import a copy of `btd6.targets` vendored into the repo. Mod Helper's own csproj does this: it imports `..\..\btd6.targets` if present, else its local `btd6.targets`.
  - (b) Reference the DLLs directly with a `GamePath` property.
  - The wiki says `BloonsTD6` is only overridden when empty (`Condition="'$(BloonsTD6)' == ''"`), so (a) works.
- CI for a public repo: the template's `build.yml` runs on `ubuntu-latest`.
  - It downloads the latest `MelonLoader.x64.zip` (`robinraju/release-downloader`, `latest: true`).
  - It clones **`doombubbles/btd6-ci-dependencies`** into `BloonsTD6/MelonLoader/Il2CppAssemblies`. That repo holds stub Il2Cpp DLLs stripped with DeepStrip "to remove all chances of hosting any Ninja Kiwi copyrighted information" (its README). It was updated for v58.2 on 2026-12-12.
  - It downloads the latest `Btd6ModHelper.dll`.
  - **Never commit generated `Il2CppAssemblies` to our repo**; use that dependencies repo in CI.

### 3.3 `BloonsTD6Mod` lifecycle and hooks

Class chain: `BloonsTD6Mod : BloonsMod : MelonMod (: MelonBase)`. Sources: `BloonsTD6 Mod Helper/BloonsTD6Mod.cs`, `BloonsMod.cs`; `MelonLoader/Melons/MelonBase.cs@v0.7.4`, `MelonMod.cs@v0.7.4`.

Initialization:
- `BloonsMod` **seals** `OnEarlyInitializeMelon()` and `OnInitializeMelon()`. Its `OnInitializeMelon` applies Harmony patches and mod hooks, then calls `OnApplicationStart()` (declared `public new virtual`) and then `OnInitialize()`. Override `OnApplicationStart` or `OnInitialize`, not `OnInitializeMelon`. `OnEarlyInitialize()` is the early hook.
- MelonBase callbacks you can still override: `OnUpdate`, `OnFixedUpdate`, `OnLateUpdate`, `OnGUI`, `OnApplicationQuit`, `OnDeinitializeMelon`, `OnLateInitializeMelon`, `OnPreferencesSaved/Loaded`, and from MelonMod `OnSceneWasLoaded/Initialized/Unloaded(int buildIndex, string sceneName)`.
- `CheatMod` is `[Obsolete("No longer used")]`.

BTD6 hooks. Each doc comment names the Harmony postfix the hook stands for:

| Hook | Postfix on |
|---|---|
| `OnTitleScreen()` | `TitleScreen.Start` ("after the game finishes loading everything") |
| `OnMainMenu()` | `MainMenu.OnEnable` |
| `OnProfileLoaded(ProfileModel)`, `PreCleanProfile`, `PostCleanProfile` | profile loading and cleaning |
| `OnGameModelLoaded(GameModel)`, `OnNewGameModel(...)` (4 overloads), `LateOnNewGameModel`, `OnGameDataLoaded(GameData)` | game model and data loading |
| `OnInGameLoaded(InGame)` | in-game screen loaded |
| `OnMatchStart()` | `InGame.StartMatch` ("restart included it seems like") |
| `OnRestart()` | `InGame.Restart` |
| `OnMatchEnd()` | `InGame.Quit` (back to the main menu from a match) |
| `OnVictory()` | `InGame.OnVictory` |
| `OnDefeat()` | `UnityToSimulation.Lose` (corrected, see note) |
| `OnRoundStart()` | `Simulation.RoundStart` (corrected) |
| `OnRoundEnd()` | `Simulation.RoundEnd` (corrected) |

> **Correction (synthesis pass, 2026-12-19).** This table first listed `Simulation.OnDefeat`, `Simulation.OnRoundStart` and `Simulation.OnRoundEnd`, which are the names in the hooks' doc comments. The Harmony attributes that actually apply are `[HarmonyPatch(typeof(UnityToSimulation), nameof(UnityToSimulation.Lose))]`, `[HarmonyPatch(typeof(Simulation), nameof(Simulation.RoundStart))]` and `[HarmonyPatch(typeof(Simulation), nameof(Simulation.RoundEnd))]`, in `Patches/Sim/UnityToSimulation_Lose.cs`, `Simulation_RoundStart.cs` and `Simulation_RoundEnd.cs` @ `1ba9e4efa0`. Doc 02 §6 already had the right names.
| `OnPauseScreenOpened/Closed(PauseScreen)` | `PauseScreen.Open` / close |
| `OnFastForwardChanged(bool)` | marked `[Obsolete("TimeManager.SetFastForward was removed")]`, **do not use** |
| `OnTowerCreated(Tower, Entity, Model)`, `OnTowerPlaced`, `OnTowerUpgraded(Tower, string upgradeName, TowerModel)`, `OnTowerSold(Tower, float)`, `OnTowerSelected/Deselected`, `OnTowerDestroyed`, `OnTowerModelChanged`, `OnTowerSaved/Loaded(Tower, TowerSaveDataModel)` | tower lifecycle |
| `OnAbilityCast(Ability)` | ability cast |
| `OnCashAdded`, `OnCashRemoved` | cash changes |
| `OnBananaPickup(Cash, float)` | banana pickup |
| `PreBloonLeaked(Bloon)`, `PostBloonLeaked`, `OnBloonCreated`, `OnBloonEmitted`, … | bloon events |
| `OnTowerInventoryInit(TowerInventory, List<TowerDetailsModel>)` | tower inventory set-up |
| `OnButtonClicked(Button, PointerEventData)` | button clicks |
| `OnPointerEnter/ExitSelectable` | pointer over a selectable |

Networking hooks (`OnConnected` and the others) are `[Obsolete("Currently disabled due to instability")]`.

For btd6-mcp, these hooks are enough to keep an event log: match start/end, rounds, defeat/victory, towers placed/upgraded/sold, abilities, and screen changes.

Logging: `ModHelper.Msg<TMod>(...)`, `ModHelper.Warning`, `ModHelper.Error`, or `LoggerInstance` / `MelonLogger`.

### 3.4 ModSettings

Wiki: `Wiki/Mod-Settings.md`. Declare `public static readonly ModSetting*` fields on the mod class.
- Types: `ModSettingInt` (`minValue`/`maxValue`/`isSlider`), `ModSettingDouble`, `ModSettingBool` (`button`), `ModSettingString` (`characterValidation`), `ModSettingButton`, `ModSettingEnum<T>`, `ModSettingHotkey`, `ModSettingFile`, `ModSettingFolder` and `ModSettingCategory`.
- Common options: `displayName`, `description`, `icon`, `requiresRestart`, `onValueChanged`, `onSave`, `customValidation`, `category`.
- Implicit conversions to the value type; `GetValue()` returns the value explicitly.

```csharp
public static readonly ModSettingInt Port = new(7643) { minValue = 1024, maxValue = 65535, requiresRestart = true };
public static readonly ModSettingBool RequireConfirm = new(false) { description = "Ask before spending currency" };
```

- Settings persist as JSON in `ModHelper.ModSettingsDirectory` = `<GAME>/BTD6ModHelper/Mod Settings/` (`ModSettingsHandler.cs` + `ModHelper.cs`). `BloonsMod.OnSaveSettings(JObject)` / `OnLoadSettings(JObject)` hook into save and load.
- Plain MelonLoader alternative: `MelonPreferences.CreateCategory(...)` / `CreateEntry(...)`, saved to `<GAME>/UserData/MelonPreferences.cfg` (`MelonPreferences.cs@v0.7.4` line 36).
- **Do not store the auth token in a ModSetting** if we want it hidden from the in-game settings UI. Use a file in UserData (see §5).

---

## 4. Running an HTTP server inside the mod

### 4.1 Does `System.Net.HttpListener` work?

- MelonLoader on IL2CPP runs mods on real CoreCLR .NET 6. The managed loader targets `net6` (`Directory.Build.props`, `MelonEnvironment.IsDotnetRuntime`). The field report in #1159 shows `CoreCLR Version: 6.0.3624.51421 (.NET 6.0.36)`. Mod Helper itself checks `ModHelper.IsNet6 => Environment.Version.Major >= 6`. So the full .NET 6 BCL is available, including `System.Net.HttpListener`, `System.Text.Json` and `System.Collections.Concurrent`.
- Evidence from existing MelonLoader mods that use HttpListener:
  - **`tokrist/racktide`** (`src/Console/Mod.cs`, pushed 2026-12-12) is a MelonLoader mod for an IL2CPP Unity 6000.6 game (its `compat/loader/README.md` covers IL2CPP metadata 108). It does `listener = new HttpListener(); listener.Prefixes.Add($"http://127.0.0.1:{Port}/"); listener.Start();` in `OnInitializeMelon`, then a `GetContextAsync()` loop. Its bridge pattern is good, and is quoted below.
  - **`derekShaheen/WickerREST`** (`WickerNetwork.cs`, `WickerServer.cs`, 2024) is a "REST Server for Mono and IL2CPP Unity Games for use with Melon Loader". It runs `HttpListener` on `http://localhost:{port}/` on a dedicated `Thread`, and dispatches to the main thread through a queue drained in `OnUpdate`.
  - **`brainrom/vroid-studio-mcp`** (`docs/architecture.md`, 2026-11) is a BepInEx IL2CPP plugin that hosts an MCP Streamable-HTTP endpoint "on HttpListener (127.0.0.1:17891/mcp)" with a main-thread queue.
- **Windows caveat:** on Windows, .NET's HttpListener is built on **HTTP.sys**, not a managed socket server. `System.Net.HttpListener.csproj` (dotnet/runtime `release/6.0`) compiles `System/Net/Windows/HttpListener.Windows.cs` when `TargetsWindows` and `ForceManagedImplementation != true`. So URL ACLs apply. Wildcard prefixes (`http://+:port/`, `http://*:port/`) need admin or `netsh http add urlacl`. Loopback prefixes are what non-admin mods use in practice: racktide uses `127.0.0.1`, WickerREST `localhost`. UNCONFIRMED: that `http://127.0.0.1:7643/` registers without admin on every Windows configuration. Verify in the prototype, and fall back to `http://localhost:7643/` if it fails.
- **Fallback if HTTP.sys causes trouble:** a minimal HTTP/1.1 server on `System.Net.Sockets.TcpListener(IPAddress.Loopback, 7643)`. This avoids URL ACLs and binds strictly to loopback. Kestrel / ASP.NET Core is **not** an option, because MelonLoader hosts `Microsoft.NETCore.App` only and the ASP.NET Core shared framework is not loaded. That is an inference: UNCONFIRMED.
- JSON: `System.Text.Json` is in the BCL (racktide uses it). `btd6.targets` also references `$(ManagedFolder)\Newtonsoft.Json.dll`, which ships with MelonLoader. Do not confuse it with `Il2CppNewtonsoft.Json`, the game's IL2CPP copy.

### 4.2 Dispatching work to the Unity main thread

The rule: **touch Il2Cpp/Unity objects only on the main thread.** The HTTP thread only parses requests, enqueues a job, and awaits the result.

The cleanest existing pattern is racktide's `Mod.cs` (MIT? license not checked). It uses a `ConcurrentQueue<Job>`; each `Job` has a `TaskCompletionSource<object>` (`TaskCreationOptions.RunContinuationsAsynchronously`), a deadline, and an interlocked state. `OnUpdate` drains a bounded number of jobs per frame:

```csharp
// tokrist/racktide src/Console/Mod.cs (excerpt)
readonly ConcurrentQueue<Job> jobs = new();
public override void OnUpdate()
{
    // All game objects are read or changed on Unity's main thread, only on request.
    for (var i = 0; i < 2 && jobs.TryDequeue(out var job); i++)
    {
        if (Environment.TickCount64 > job.Deadline || Interlocked.CompareExchange(ref job.State, 1, 0) != 0)
        { job.Done.TrySetException(new TimeoutException("The game did not respond. Load a saved game.")); continue; }
        try { job.Done.TrySetResult(job.Run()); }
        catch (Exception ex) { job.Done.TrySetException(ex); }
        finally { Interlocked.Exchange(ref job.State, 2); }
    }
}
```

WickerREST uses a plain `Queue<(Action, HttpListenerResponse)>` that is enqueued from the listener thread and dequeued in `OnUpdate`. That queue is **not thread-safe**. Use `ConcurrentQueue` instead.

Mod Helper's own helper is `BTD_Mod_Helper.Api.TaskScheduler` (`Api/Helpers/TaskScheduler.cs`):
- `ScheduleTask(Action, Func<bool> waitCondition = null)`, `ScheduleTask(Action, ScheduleType, int amountToWait, ...)` with `ScheduleType.WaitForFrames / WaitForSeconds / WaitForSecondsScaled`, `ScheduleTask(Action, Func<bool> waitCondition, Func<bool> stopCondition)`, `ScheduleTask(IEnumerator)` and `yieldInstruction.ContinueWith(...)`.
- All of these call **`MelonCoroutines.Start`**. In `MelonLoader/Utils/MelonCoroutines.cs@v0.7.4` that either appends to a plain `List<IEnumerator> _queue` or calls `SupportModule.Interface.StartCoroutine(routine)`, which goes into Unity. **Neither is thread-safe, so do not call `TaskScheduler` or `MelonCoroutines` from the HTTP thread.** Use them only from main-thread code. They are good for multi-frame actions such as "click, wait for screen, continue" once the job is already running on the main thread.
- `PopupScreen.instance.SafelyQueue(...)` (`Extensions/UnityExtensions/PopupScreenExt.cs`) is `TaskScheduler.ScheduleTask` with a "no popup active" wait condition. This is useful for UI flows. It exists because "trying to show a popup while there already is one can cause a game crash".

Recommended for btd6-mcp:
- `ConcurrentQueue<Job>` drained in `OnUpdate`, with a per-frame time budget rather than a fixed count, plus a per-job timeout.
- Long-running actions (menu navigation, waiting for a round) become main-thread coroutine jobs that complete their `TaskCompletionSource` when done.
- Note: `OnUpdate` runs while the game is paused, since Unity's Update keeps running, but timing differs across scene loads. UNCONFIRMED for BTD6 loading screens. Jobs should fail fast with a "busy/loading" error when there is no `InGame` instance or `Game.instance`.

### 4.3 IL2CPP threading pitfalls

1. **Unattached threads.** Calling into IL2CPP from a thread the IL2CPP runtime does not know can crash, because the GC does not see that thread's references. Il2CppInterop exposes `IL2CPP.il2cpp_thread_attach(IL2CPP.il2cpp_domain_get())`, `il2cpp_thread_detach` and `il2cpp_thread_current()` (`Il2CppInterop.Runtime/IL2CPP.cs`, BepInEx/Il2CppInterop). An example of attaching a worker thread is `VedalAI/neuro-amongus` `Neuro/Threading/ParallelThreadWorker.cs` (BepInEx IL2CPP):
   ```csharp
   _thread = new Thread(() => {
       Thread.BeginThreadAffinity();
       IL2CPP.il2cpp_thread_attach(IL2CPP.il2cpp_domain_get());
       RunThread();
       Thread.EndThreadAffinity();
   });
   ```
   Attaching only makes IL2CPP calls *possible*. Unity APIs are still main-thread-only. **Our design avoids attaching entirely:** the HTTP thread never touches an Il2Cpp type, not even `Il2CppSystem.String`, Il2Cpp-backed models, or `Object.ToString()` on game objects. Serialize to plain .NET DTOs on the main thread before handing data back.
2. **Thread-pool threads are not attached.** `async` continuations after `await listener.GetContextAsync()` run on thread-pool threads, so the same rule applies.
3. **Stale references.** Do not cache Il2Cpp object references across frames or scene loads to use from other threads. IL2CPP can collect objects that are referenced only from managed (CoreCLR) memory, because the IL2CPP GC cannot see CoreCLR roots. The #1159 field report describes BTD6 crashing in IL2CPP's liveness walk on scene loads, worse under heavy per-frame Il2CppInterop use; the reporter infers that something leaves a reference to an invalid object on the IL2CPP heap. Mitigations: re-resolve objects by id on each job (for example find a tower by its `Id`), keep per-frame Il2Cpp work minimal, and do no polling. Only do work when a request arrives or a hook fires.
4. **Thread exit crash (ML ≤ 0.7.3).** PR #1248: UnityPlayer's `CloseHandle` on thread cleanup could fail-fast through MelonLoader's console hook with exit `0xC0000602`, leaving nothing in `Latest.log`. It is fixed in 0.7.4. On 0.7.3, prefer **one long-lived listener thread** (or the default thread pool) over creating and destroying many threads. This is an inference: the PR reproduced the bug in a different Unity 6000.6 game.
5. **Shutdown.** Stop the listener in `OnApplicationQuit` / `OnDeinitializeMelon`: cancel the token, call `listener.Stop()`/`Close()`, and fail pending jobs. racktide stops its listener in `OnDeinitializeMelon`.
6. **Il2Cpp casting and collections.** Use `.Cast<T>()` / `.TryCast<T>()`, not C# casts. Use `Il2CppSystem.Collections.Generic.List` and convert explicitly (wiki `IL2CPP-Is-Weird.md`).

### 4.4 Libraries

Anything beyond the BCL, MelonLoader's `net6` folder and Mod Helper must be merged with `<IncludeLibs>` (ILRepack) or placed in `<GAME>/UserLibs` (see §3.2). Prefer BCL-only: `HttpListener` + `System.Text.Json`.

---

## 5. UserData and file I/O

- `MelonLoader.Utils.MelonEnvironment` (`MelonLoader/Utils/MelonEnvironment.cs@v0.7.4`):
  - `MelonBaseDirectory` = `LoaderConfig.Current.Loader.BaseDirectory`, which is the game folder unless `--melonloader.basedir` is set.
  - `UserDataDirectory` = `Path.Combine(MelonBaseDirectory, "UserData")` → `J:\SteamLibrary\steamapps\common\BloonsTD6\UserData`.
  - Also `ModsDirectory`, `PluginsDirectory`, `UserLibsDirectory`, `MelonLoaderDirectory`, `Il2CppAssembliesDirectory`, `GameRootDirectory`, `GameExecutablePath`.
- Usage pattern (racktide):
  ```csharp
  using MelonLoader.Utils;
  var dir = Path.Combine(MelonEnvironment.UserDataDirectory, "btd6-mcp");
  Directory.CreateDirectory(dir);
  File.WriteAllText(Path.Combine(dir, "token"), token);
  ```
- For btd6-mcp:
  - Generate a random token on first run (racktide: `Convert.ToHexString(RandomNumberGenerator.GetBytes(32))`) and write it to `UserData/btd6-mcp/token`. The TypeScript MCP server reads it from the configured game path or an env var.
  - Write logs and screenshots to the same folder.
  - Plain `System.IO` works. There are no Il2Cpp concerns, and file I/O is safe from any thread.
- Mod Helper's own data lives in `<GAME>/BTD6ModHelper/` (normal build). Its `ModSaveData` class saves per-match data (wiki `Saving-Persistent-Data.md`), which we do not need.

---

## 6. Quick-start checklist (for the README / ADR)

1. Install .NET 6 Desktop Runtime x64, or rely on ML's portable fallback.
2. Extract `MelonLoader.x64.zip` (0.7.3, or 0.7.4 after testing) into the BTD6 folder.
3. Launch BTD6 once. Wait for Il2Cpp assembly generation, which needs internet, then quit.
4. Drop `Btd6ModHelper.dll` 3.6.15 into `Mods/` and launch again. This creates `Documents/BTD6 Mod Sources/btd6.targets`.
5. Build btd6-mcp, which copies `Btd6Mcp.dll` to `Mods/`. On launch it writes `UserData/btd6-mcp/token` and listens on `127.0.0.1:7643`.

---

## Open questions

1. **MelonLoader 0.7.3 vs 0.7.4 on BTD6 v58.2 / Unity 6000.3.28f1.** 0.7.4 is one day old. Does it fix the intermittent native crashes reported for 0.7.3? Does Mod Helper 3.6.15 work on it? Does Mod Helper's Install Guide move its recommendation? This needs a hands-on test.
2. **Exact zip contents** of `MelonLoader.x64.zip` v0.7.4 (and v0.7.3). Is there a separate `dobby.dll`? Which files are under `MelonLoader/`? I could not confirm without downloading.
3. **Leftover `version.dll`** when upgrading 0.7.3 → 0.7.4 (new `winhttp.dll`): could both load, or conflict? The Install Guide's uninstall steps still name `version.dll`.
4. **HttpListener prefix ACL.** Does `http://127.0.0.1:7643/` register under HTTP.sys as a non-admin user on all Windows 11 setups, or should we use `http://localhost:7643/` or a `TcpListener` fallback?
5. **`OnUpdate` during loading screens and scene transitions in BTD6.** Does it keep ticking (so jobs don't stall), and which game singletons (`InGame.instance`, `Game.instance`) are null at those times?
6. **`messages.json` semantics.** Why `GameVersionMin: "58.2"` was set in 2025-09, and whether ML 0.7.2 stable (Mod Helper's still-"recommended" version) actually works on Unity 6000.3. The field report suggests 0.7.3 is the de facto version.
7. **GC/liveness crash risk** from holding Il2Cpp references in managed memory (#1159). Does Il2CppInterop 1.6.0 (ML 0.7.4) change this?
8. **License of `tokrist/racktide`** (I quoted a short snippet as a pattern reference). I did not check it. Write our own implementation rather than copying.
9. **Il2Cpp member names.** Mod Helper hook names map to game methods (`InGame.StartMatch`, `Simulation.OnRoundStart`, and so on) that can change between BTD6 versions. For example `TimeManager.SetFastForward` was removed, which made `OnFastForwardChanged` obsolete. Re-verify against `MelonLoader/Il2CppAssemblies/Assembly-CSharp.dll` after each game update.
