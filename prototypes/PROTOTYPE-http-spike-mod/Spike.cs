// PROTOTYPE, throwaway. GET http://127.0.0.1:7643/state  and  /screenshot
using System.Collections;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using BTD_Mod_Helper;
using BTD_Mod_Helper.Extensions;
using Il2CppAssets.Scripts.Unity;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using MelonLoader;
using UnityEngine;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;

[assembly: MelonInfo(typeof(PrototypeSpike.Spike), "PROTOTYPE-HttpSpike", "0.0.1", "btd6-mcp")]
[assembly: MelonGame("Ninja Kiwi", "BloonsTD6")]

namespace PrototypeSpike;

public class Spike : BloonsTD6Mod
{
    static readonly ConcurrentQueue<(Func<object> work, TaskCompletionSource<object> tcs)> Jobs = new();
    static readonly ConcurrentQueue<TaskCompletionSource<object>> Shots = new();
    HttpListener listener;

    public override void OnApplicationStart()
    {
        listener = new HttpListener();
        listener.Prefixes.Add("http://127.0.0.1:7643/");
        try { listener.Start(); MelonLogger.Msg("[PROTO] listening on 127.0.0.1:7643"); }
        catch (Exception e) { MelonLogger.Error("[PROTO] listener failed: " + e); return; }
        new Thread(Serve) { IsBackground = true, Name = "proto-http" }.Start();
    }

    void Serve()
    {
        while (listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = listener.GetContext(); } catch { return; }
            try
            {
                var path = ctx.Request.Url.AbsolutePath;
                var tid = Environment.CurrentManagedThreadId;
                if (path == "/screenshot")
                {
                    var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
                    Shots.Enqueue(tcs);
                    if (!tcs.Task.Wait(5000)) { Write(ctx, 504, "{\"error\":\"timeout\"}", "application/json"); continue; }
                    var png = (byte[])tcs.Task.Result;
                    ctx.Response.ContentType = "image/png"; ctx.Response.OutputStream.Write(png); ctx.Response.Close();
                    continue;
                }
                var q = System.Web.HttpUtility.ParseQueryString(ctx.Request.Url.Query);
                Func<object> work = path switch
                {
                    "/start" => () => StartMatch(q["map"] ?? "Tutorial", q["difficulty"] ?? "Easy", q["mode"] ?? "Standard"),
                    "/place" => () => Place(q["tower"], float.Parse(q["x"]), float.Parse(q["y"])),
                    "/upgrade" => () => Upgrade(int.Parse(q["id"]), int.Parse(q["path"])),
                    "/round" => () => { InGame.instance.bridge.StartRound(); return new { started = true }; },
                    "/menu" => () => new { menu = Il2CppAssets.Scripts.Unity.Menu.MenuManager.instance?.GetCurrentMenuName(), transitioning = Il2CppAssets.Scripts.Unity.Menu.MenuManager.instance?.IsTransitioning },
                    _ => () => ReadState(tid),
                };
                var job = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
                Jobs.Enqueue((work, job));
                var ok = job.Task.Wait(3000);
                Write(ctx, ok ? 200 : 504, ok ? JsonSerializer.Serialize(job.Task.Result) : "{\"error\":\"timeout\"}", "application/json");
            }
            catch (Exception e) { try { Write(ctx, 500, JsonSerializer.Serialize(new { error = e.ToString() }), "application/json"); } catch { } }
        }
    }

    static object ReadState(int httpThread)
    {
        var inGame = InGame.instance;
        var bridge = inGame?.bridge;
        return new
        {
            httpThread, mainThread = Environment.CurrentManagedThreadId,
            inMatch = bridge != null,
            cash = bridge?.GetCash(bridge.GetInputId()),
            round = bridge == null ? (int?)null : bridge.GetCurrentRound() + 1,
            endRound = bridge?.GetEndRound(),
            lives = bridge?.simulation?.health?.Value,
            towers = bridge?.GetAllTowers()?.ToList()?.Select(t => new { id = t.Id.Id, baseId = t.Def.baseId, tiers = t.Def.tiers.ToArray(), x = t.position.x, y = t.position.y }).ToArray(),
            canGetFlagged = Game.instance?.CanGetFlagged(),
            accountFlagged = Game.instance?.IsAccountFlagged(),
            fastForward = Il2CppAssets.Scripts.Simulation.TimeManager.FastForwardActive,
            screen = new { Screen.width, Screen.height },
        };
    }

    static readonly ConcurrentQueue<string> Callbacks = new();

    static object StartMatch(string map, string difficulty, string mode)
    {
        Il2CppAssets.Scripts.Unity.UI_New.Popups.PopupScreen.instance?.HideAllPopups();
        Il2CppAssets.Scripts.Unity.Menu.MenuManager.instance.CloseAllMenus();
        MelonCoroutines.Start(StartLater(map, difficulty, mode));
        return new { queued = true, map, difficulty, mode };
    }

    static IEnumerator StartLater(string map, string difficulty, string mode)
    {
        var mm = Il2CppAssets.Scripts.Unity.Menu.MenuManager.instance;
        var until = DateTime.UtcNow.AddSeconds(10);
        while (mm.IsTransitioning && DateTime.UtcNow < until) yield return null;
        yield return new WaitForSecondsRealtime(1f);
        InGameData.CreateNewInstance();
        var d = InGameData.Editable;
        d.SetupNormalGame(map, null);
        d.selectedMap = map; d.selectedDifficulty = difficulty; d.selectedMode = mode;
        MelonLogger.Msg($"[PROTO] LoadGame {map}/{difficulty}/{mode}");
        Il2CppAssets.Scripts.Unity.UI_New.UI.instance.LoadGame(null, null, null, true, false);
    }

    static object Place(string tower, float x, float y)
    {
        var bridge = InGame.instance.bridge;
        var model = InGame.instance.GetGameModel().GetTowerFromId(tower);
        var pos = new Vector2(x, y);
        var inputId = bridge.GetInputId();
        var can = bridge.CanPlaceTowerAt(pos, model, inputId, Il2CppAssets.Scripts.ObjectId.Invalid);
        var before = bridge.GetCash(inputId);
        bridge.CreateTowerAt(inputId, pos, model, Il2CppAssets.Scripts.ObjectId.Invalid, false,
            new System.Action<bool>(ok => Callbacks.Enqueue($"place {tower} -> {ok}")), false, false, false, -1, true, -1);
        return new { tower, canPlace = can, cashBefore = before, modelCost = model?.cost };
    }

    static object Upgrade(int id, int path)
    {
        var bridge = InGame.instance.bridge;
        var tts = bridge.GetAllTowers().ToList().First(t => t.Id.Id == id);
        var before = bridge.GetCash(bridge.GetInputId());
        bridge.UpgradeTower(bridge.GetInputId(), tts.Id, path, 0, new System.Action<bool>(ok => Callbacks.Enqueue($"upgrade {id} path {path} -> {ok}")));
        return new { id, path, cashBefore = before, tiersBefore = tts.Def.tiers.ToArray() };
    }

    public override void OnUpdate()
    {
        var budget = DateTime.UtcNow.AddMilliseconds(4);
        while (DateTime.UtcNow < budget && Jobs.TryDequeue(out var j))
        {
            try { j.tcs.SetResult(j.work()); } catch (Exception e) { j.tcs.SetException(e); }
        }
        while (Callbacks.TryDequeue(out var c)) MelonLogger.Msg("[PROTO] callback " + c);
        if (Shots.TryDequeue(out var s)) MelonCoroutines.Start(Capture(s));
    }

    static IEnumerator Capture(TaskCompletionSource<object> tcs)
    {
        yield return new WaitForEndOfFrame();
        try
        {
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            var png = ImageConversion.EncodeToPNG(tex);
            UnityEngine.Object.Destroy(tex);
            tcs.SetResult(png.ToArray());
        }
        catch (Exception e) { tcs.SetException(e); }
    }

    static void Write(HttpListenerContext ctx, int code, string body, string type)
    {
        ctx.Response.StatusCode = code; ctx.Response.ContentType = type;
        var b = Encoding.UTF8.GetBytes(body); ctx.Response.OutputStream.Write(b); ctx.Response.Close();
    }
}
