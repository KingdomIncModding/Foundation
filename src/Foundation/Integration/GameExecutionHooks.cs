using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Assets.Source.Flow;
using Assets.Source.Player;
using Assets.Source.Util;
using HarmonyLib;
using LightJson;
using LightJson.Serialization;

namespace KingdomFoundation.Api
{
    /// <summary>
    /// Execution-scope hook service. Bound Harmony patches remain installed as an idle cache while Foundation runs
    /// to avoid repeated dynamic method recompilation; <see cref="Shutdown"/> removes all patches and clears state.
    /// </summary>
    internal sealed class GameExecutionHooks : IGameExecutionHooks
    {
        private static readonly object Gate = new object();
        internal static readonly Harmony Harmony = new Harmony("urakka.kingdominc.foundation.execution-hooks");
        internal static readonly ConcurrentDictionary<MethodBase, string> Targets = new ConcurrentDictionary<MethodBase, string>();
        internal static readonly ConcurrentDictionary<string, GameExecutionSubscription[]> Subscriptions = new ConcurrentDictionary<string, GameExecutionSubscription[]>();

        internal static void Shutdown()
        {
            lock (Gate)
            {
                foreach (var method in Targets.Keys.ToArray())
                    Harmony.Unpatch(method, HarmonyPatchType.All, Harmony.Id);
                Targets.Clear();
                Subscriptions.Clear();
            }
        }

        public IDisposable Subscribe(string modId, string hookId, Func<GameExecutionCall, object> begin, Action<GameExecutionCall, object> end)
            => SubscribeCore(modId, hookId, () => Resolve(hookId).ToArray(), begin, end);
        public IDisposable SubscribeActivity(string modId, Func<GameActivityCall, object> begin, Action<GameActivityCall, object> end)
            => SubscribeCore(modId, GameExecutionPoints.BuildingActivity, () => Resolve(GameExecutionPoints.BuildingActivity).ToArray(), null, null, begin, end);
        public IDisposable SubscribeActivity(string modId, Func<GameActivityCall, bool> isInterested, Func<GameActivityCall, object> begin, Action<GameActivityCall, object> end)
        {
            if (isInterested == null) throw new ArgumentNullException(nameof(isInterested));
            return SubscribeCore(modId, GameExecutionPoints.BuildingActivity, () => Resolve(GameExecutionPoints.BuildingActivity).ToArray(), null, null, begin, end, isInterested);
        }
        public IDisposable SubscribeActivityExternal(string modId, MethodBase method, Func<GameActivityCall, object> begin, Action<GameActivityCall, object> end)
        {
            ValidateExternal(method);
            return SubscribeCore(modId, ExternalId(method), () => new[] { method }, null, null, begin, end);
        }
        public IDisposable SubscribeExternal(string modId, MethodBase method, Func<GameExecutionCall, object> begin, Action<GameExecutionCall, object> end)
        {
            ValidateExternal(method);
            return SubscribeCore(modId, ExternalId(method), () => new[] { method }, begin, end);
        }
        private static string ExternalId(MethodBase method) => "external:" + method.Module.ModuleVersionId + ":" + method.MetadataToken;
        private static void ValidateExternal(MethodBase method)
        {
            if (method == null) throw new ArgumentNullException(nameof(method));
            if (method.DeclaringType?.Assembly == typeof(GamePlayer).Assembly) throw new ArgumentException("Native targets require a stable Foundation hook identifier.", nameof(method));
        }
        private IDisposable SubscribeCore(string modId,string hookId,Func<MethodBase[]> resolve,Func<GameExecutionCall,object> begin,Action<GameExecutionCall,object> end,
            Func<GameActivityCall,object> activityBegin = null, Action<GameActivityCall,object> activityEnd = null, Func<GameActivityCall,bool> activityFilter = null)
        {
            if (string.IsNullOrWhiteSpace(modId)) throw new ArgumentException("A mod identifier is required.", nameof(modId));
            if (activityBegin == null && begin == null) throw new ArgumentNullException(nameof(begin));
            if (activityEnd == null && end == null) throw new ArgumentNullException(nameof(end));
            lock (Gate)
            {
                if (!Subscriptions.ContainsKey(hookId))
                {
                    var methods = resolve();
                    if (methods.Length == 0 || methods.Any(method => method == null || method.IsAbstract))
                        throw new MissingMethodException("Foundation execution hook is unavailable: " + hookId);
                    Subscriptions[hookId] = Array.Empty<GameExecutionSubscription>();
                    try
                    {
                        foreach (var method in methods)
                        {
                            Targets[method] = hookId;
                            Harmony.Patch(method,
                                prefix: new HarmonyMethod(typeof(GameExecutionHooks), PrefixFor(method)) { priority = Priority.First },
                                postfix: new HarmonyMethod(typeof(GameExecutionHooks), nameof(Returned)) { priority = Priority.Last },
                                finalizer: new HarmonyMethod(typeof(GameExecutionHooks), nameof(Ended)) { priority = Priority.Last });
                        }
                    }
                    catch
                    {
                        foreach (var method in methods) { Harmony.Unpatch(method, HarmonyPatchType.All, Harmony.Id); Targets.TryRemove(method, out _); }
                        Subscriptions.TryRemove(hookId, out _); throw;
                    }
                }
                var entry = new GameExecutionSubscription(modId, begin, end, item => Remove(hookId, item), activityBegin, activityEnd, activityFilter);
                Subscriptions[hookId] = Subscriptions[hookId].Concat(new[] { entry }).ToArray();
                return entry;
            }
        }
        private static void Remove(string id, GameExecutionSubscription entry)
        {
            lock (Gate)
            {
                if (Subscriptions.TryGetValue(id, out var existing))
                    Subscriptions[id] = existing.Where(item => item != entry).ToArray();
            }
        }
        private static IEnumerable<MethodBase> Resolve(string id)
        {
            switch (id)
            {
                case GameExecutionPoints.Autosave: return One(typeof(SaveGame), "StoreAutosaveState", typeof(string));
                case GameExecutionPoints.Save: return One(typeof(SaveGame), "DoSave", typeof(string));
                case GameExecutionPoints.Store: return One(typeof(SaveGame), "Store", typeof(JsonObject), typeof(string), typeof(SaveGameFormat));
                case GameExecutionPoints.Snapshot: return One(typeof(SaveGame), "SaveCurrentState");
                case GameExecutionPoints.KingdomSerialize: return One(typeof(GamePlayer), "ToJson");
                case GameExecutionPoints.SeedObject: return One(typeof(SeedGenerator), "Add", typeof(JsonObject));
                case GameExecutionPoints.JsonRender: return One(typeof(JsonWriter), "Serialize", typeof(JsonValue));
                case GameExecutionPoints.WorkspaceSerialize: return One(typeof(FlowDiagram), "ToJson");
                case GameExecutionPoints.BuildingSerialize: return One(typeof(FlowElement), "ToJson");
                case GameExecutionPoints.PipeSerialize: return One(typeof(FlowPipe), "ToJson");
                case GameExecutionPoints.PortSerialize: return One(typeof(FlowIO), "ToJson");
                case GameExecutionPoints.DecorationSerialize:
                    return typeof(FlowDeco).Assembly.GetTypes().Where(type => typeof(FlowDeco).IsAssignableFrom(type))
                        .Select(type => type.GetMethod("ToJson", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null))
                        .Where(method => method != null && !method.IsAbstract);
                case GameExecutionPoints.Recall: return One(typeof(SaveGameFile), "Recall");
                case GameExecutionPoints.Load: return One(typeof(SaveGame), "LoadState", typeof(JsonObject));
                case GameExecutionPoints.WorkspaceEdit: return EditMethods();
                case GameExecutionPoints.DeconstructionUpdate: return One(typeof(Assets.Behaviour.UI.HUD.DeconstructOverlay),"Update");
                case GameExecutionPoints.WarUpdate:return One(typeof(Assets.Source.Adventure.WarProgress),"UpdateWar");
                case GameExecutionPoints.BuildingActivity:
                    var names=new HashSet<string>{"Update","DoManualCraft","DoCollect","QueueCraft","SoldierDied","UpdateQuestProgress"};
                    return typeof(FlowElement).Assembly.GetTypes().Where(type=>typeof(FlowElement).IsAssignableFrom(type)).SelectMany(type=>type.GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.DeclaredOnly))
                        .Where(method=>names.Contains(method.Name) && !method.IsAbstract && !method.ContainsGenericParameters);
                default: throw new ArgumentException("Unknown Foundation execution hook: " + id, nameof(id));
            }
        }
        private static MethodBase[] One(Type type, string name, params Type[] args) => new MethodBase[] { AccessTools.Method(type, name, args) };
        private static IEnumerable<MethodBase> EditMethods()
        {
            var methods=new HashSet<MethodBase>();
            AddEdit(methods,typeof(Assets.Behaviour.Flow.WorldFlowElement),"OnPointerClick","AttemptStackElement");
            AddEdit(methods,typeof(Assets.Behaviour.Flow.WorldFlowGhost),"OnDragDropEnd");
            AddEdit(methods,typeof(Assets.Behaviour.Flow.WorldFlowIO),"OnPointerClick","OnBeginDrag","_startDragDrop","OnDragDropEnd","OnDragDropCancel");
            AddEdit(methods,typeof(Assets.Behaviour.Flow.WorldFlowLabel),"OnPointerClick","OnBeginDrag","OnDragDropEnd","OnDragDropCancel");
            AddEdit(methods,typeof(Assets.Behaviour.Flow.WorldFlowDecoMover),"StartDragDrop","OnDragDropEnd","OnDragDropCancel");
            AddEdit(methods,typeof(Assets.Behaviour.Flow.WorldFlowDecoResizer),"StartDragDrop","OnDragDropEnd","OnDragDropCancel");
            AddEdit(methods,typeof(Assets.Behaviour.Flow.WorldFlowPipeNode),"StartDragDrop","OnDragDropEnd","OnDragDropCancel");
            AddEdit(methods,typeof(Assets.Behaviour.Flow.WorldFlowPipe),"AddNewNode","RemoveNode");
            AddEdit(methods,typeof(Assets.Behaviour.Flow.WorldFlowUpgrade),"SelectNewUpgrade");
            AddEdit(methods,typeof(Assets.Behaviour.UI.DragDropManager),"SetDragDropTarget","_dropTarget","CancelDragDrop");
            AddEdit(methods,typeof(Assets.Behaviour.UI.GameUI),"ToggleDeconstructMode");
            AddEdit(methods,typeof(Assets.Behaviour.UI.Deco.DecoOptionsPopup),"UpdateLabel","UpdateLock","UpdateAnchor");
            AddEdit(methods,typeof(Assets.Behaviour.UI.Deco.DecoOptionsStyle),"StyleSelected");
            return methods.OrderBy(method=>method.DeclaringType.FullName).ThenBy(method=>method.Name);
        }
        private static void AddEdit(HashSet<MethodBase> result,Type type,params string[] names)
        {
            foreach(var name in names)
            {
                var matches=type.GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.DeclaredOnly).Where(method=>method.Name==name).ToArray();
                if(matches.Length==0)throw new MissingMethodException(type.FullName,name);
                foreach(var method in matches)result.Add(method);
            }
        }
        private static string PrefixFor(MethodBase method)
        {
            if (method.IsStatic) return nameof(BeginStatic);
            var parameters = method.GetParameters();
            if (method.Name == "Update" && parameters.Length == 1 && parameters[0].ParameterType == typeof(float)) return nameof(BeginUpdate);
            return parameters.Length == 0 ? nameof(BeginNoArguments) : nameof(Begin);
        }
        private static void Begin(object __instance, object[] __args, MethodBase __originalMethod, out GameExecutionFrame __state)
            => BeginScope(__instance, __args, __originalMethod, 0f, false, out __state);
        private static void BeginUpdate(object __instance, float __0, MethodBase __originalMethod, out GameExecutionFrame __state)
            => BeginScope(__instance, null, __originalMethod, __0, true, out __state);
        private static void BeginNoArguments(object __instance, MethodBase __originalMethod, out GameExecutionFrame __state)
            => BeginScope(__instance, Array.Empty<object>(), __originalMethod, 0f, false, out __state);
        private static void BeginScope(object instance, object[] args, MethodBase method, float delta, bool update, out GameExecutionFrame state)
        {
            var id = Targets[method];
            var entries = Subscriptions[id];
            if (entries.Length == 0) { state = null; return; }
            state = null;
            var subject = GameValueCodec.Wrap(instance);
            var operation = Operation(method);
            var activity = new GameActivityCall(subject, operation, delta);
            for (int i = 0; i < entries.Length; i++)
            {
                if (!entries[i].Active) continue;
                try
                {
                    if (entries[i].ActivityFilter != null && !entries[i].ActivityFilter(activity)) continue;
                    if (state == null)
                    {
                        state = GameExecutionFrame.Rent(entries);
                        state.Subject = subject; state.Operation = operation; state.Delta = delta;
                    }
                    if (entries[i].ActivityBegin != null) state.States[i] = entries[i].ActivityBegin(activity);
                    else
                    {
                        if (state.Legacy == null) state.Legacy = new GameExecutionCall(id, operation, instance, args ?? (update ? new object[] { delta } : Array.Empty<object>()), entries);
                        state.States[i] = state.Legacy.States[i] = entries[i].Begin(state.Legacy);
                    }
                }
                catch (Exception error) { FoundationApi.Report(error); }
            }
        }
        private static void BeginStatic(object[] __args, MethodBase __originalMethod, out GameExecutionFrame __state) => Begin(null, __args, __originalMethod, out __state);
        private static string Operation(MethodBase method)
        {
            switch(method.Name)
            {
                case "Update":return "Update";
                case "DoManualCraft":return "DoManualCraft";
                case "DoCollect":return "DoCollect";
                case "QueueCraft":return "QueueCraft";
                case "SoldierDied":return "SoldierDied";
                case "UpdateQuestProgress":return "UpdateQuestProgress";
                default:return "";
            }
        }
        private static void Returned(bool __runOriginal, GameExecutionFrame __state) { if (__state?.Legacy != null) __state.Legacy.OriginalRan = __runOriginal; }
        private static Exception Ended(Exception __exception, bool __runOriginal, GameExecutionFrame __state)
        {
            if (__state == null) return __exception;
            if (__state.Legacy != null) { __state.Legacy.Exception = __exception; __state.Legacy.OriginalRan = __runOriginal; }
            var activity = new GameActivityCall(__state.Subject, __state.Operation, __state.Delta, __runOriginal, __exception);
            try
            {
                for (int i = __state.Observers.Length - 1; i >= 0; i--)
                {
                    if (ReferenceEquals(__state.States[i], GameExecutionCall.BeginFailed)) continue;
                    // Finish started scopes even when disposed during the original call.
                    var entry = __state.Observers[i];
                    try
                    {
                        if (entry.ActivityEnd != null) entry.ActivityEnd(activity, __state.States[i]);
                        else entry.End(__state.Legacy, __state.States[i]);
                    }
                    catch (Exception error) { FoundationApi.Report(error); }
                }
            }
            finally { __state.Release(); }
            return __exception;
        }
    }
}
