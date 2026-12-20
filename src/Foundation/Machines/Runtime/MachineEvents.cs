using System;
using System.Collections.Generic;
using System.Text;
using Assets.Source.Flow;
using Assets.Source.Player;

namespace KingdomFoundation.Machines
{
    /// <summary>Structural + configuration observation. Continuous progress is deliberately excluded.</summary>
    public sealed class MachineEvents
    {
        private sealed class View
        {
            public FlowElement Native;
            public int Flow;
            public string State;
            public string Layout;
        }

        private readonly Dictionary<string, View> _previous = new Dictionary<string, View>();
        private readonly Dictionary<string, View> _current = new Dictionary<string, View>();
        private readonly List<Action<MachineChangeEvent>> _observers = new List<Action<MachineChangeEvent>>();
        private Action<MachineChangeEvent>[] _observerSnapshot = Array.Empty<Action<MachineChangeEvent>>();
        private readonly StringBuilder _sb = new StringBuilder(256);
        private GamePlayer _lastPlayer;
        private bool _initialized;

        private sealed class Token : IDisposable
        {
            private readonly MachineEvents _owner;
            private readonly Action<MachineChangeEvent> _observer;
            private bool _disposed;
            public Token(MachineEvents owner, Action<MachineChangeEvent> observer)
            {
                _owner = owner;
                _observer = observer;
            }

            public void Dispose()
            {
                MachineThread.Verify();
                if (_disposed)
                    return;
                _disposed = true;
                _owner.Unsubscribe(_observer);
            }
        }

        private void Unsubscribe(Action<MachineChangeEvent> observer)
        {
            if (_observers.Remove(observer))
            {
                _observerSnapshot = _observers.Count == 0 ? Array.Empty<Action<MachineChangeEvent>>() : _observers.ToArray();
                if (_observers.Count == 0)
                {
                    _previous.Clear();
                    _current.Clear();
                    _initialized = false;
                }
            }
        }

        public IDisposable Subscribe(Action<MachineChangeEvent> observer)
        {
            MachineThread.Verify();
            if (observer == null)
                throw new ArgumentNullException(nameof(observer));
            bool wasEmpty = _observers.Count == 0;
            _observers.Add(observer);
            _observerSnapshot = _observers.ToArray();
            if (wasEmpty && !_initialized && MachineThread.Player != null)
                Scan();
            return new Token(this, observer);
        }

        private void Publish(MachineChangeKind type, string guid, View view)
        {
            if (view == null || view.Native == null)
                return;
            var snapshot = _observerSnapshot;
            if (snapshot.Length == 0)
                return;
            var evt = new MachineChangeEvent(type, new MachineIdentity(guid, view.Flow), view.Native.ElementType);
            for (int i = 0; i < snapshot.Length; i++)
                try
                {
                    snapshot[i](evt);
                }
                catch (Exception ex)
                {
                    MachineRuntime.ReportCallbackError("Machine event listener", ex);
                }
        }

        internal void Scan()
        {
            var player = MachineThread.Player;
            if (!ReferenceEquals(player, _lastPlayer))
            {
                _previous.Clear();
                _current.Clear();
                _initialized = false;
                _lastPlayer = player;
                FoundationMachineApi.Telemetry.ClearWorld();
            }

            if (player == null || _observers.Count == 0)
                return;

            _current.Clear();
            for (int flowIndex = 0; flowIndex < player.Flows.Count; flowIndex++)
            {
                var elements = player.Flows[flowIndex].Elements;
                for (int i = 0; i < elements.Count; i++)
                {
                    var el = elements[i];
                    if (el == null || string.IsNullOrEmpty(el.Guid))
                        continue;
                    if (_current.ContainsKey(el.Guid))
                    {
                        MachineRuntime.LogWarning("Duplicate native GUID in active kingdom: " + el.Guid);
                        continue;
                    }

                    _current.Add(el.Guid, new View { Native = el, Flow = flowIndex, State = Fingerprint(el), Layout = PortLayout(el) });
                }
            }

            if (_initialized)
            {
                foreach (var pair in _previous)
                    if (!_current.ContainsKey(pair.Key))
                        Publish(MachineChangeKind.Removed, pair.Key, pair.Value);
                foreach (var pair in _current)
                {
                    if (!_previous.TryGetValue(pair.Key, out View old))
                    {
                        Publish(MachineChangeKind.Added, pair.Key, pair.Value);
                        continue;
                    }

                    if (!ReferenceEquals(old.Native, pair.Value.Native))
                    {
                        Publish(MachineChangeKind.Removed, pair.Key, old);
                        Publish(MachineChangeKind.Added, pair.Key, pair.Value);
                        continue;
                    }

                    if (old.Flow != pair.Value.Flow)
                        Publish(MachineChangeKind.MovedFlow, pair.Key, pair.Value);
                    if (old.Layout != pair.Value.Layout)
                        Publish(MachineChangeKind.PortsChanged, pair.Key, pair.Value);
                    if (old.State != pair.Value.State)
                        Publish(MachineChangeKind.SettingsChanged, pair.Key, pair.Value);
                }
            }

            _previous.Clear();
            foreach (var p in _current)
                _previous.Add(p.Key, p.Value);
            _current.Clear();
            _initialized = true;
        }

        private string PortLayout(FlowElement el)
        {
            _sb.Clear();
            _sb.Append(el.Inputs.Count).Append('|').Append(el.Outputs.Count);
            for (int i = 0; i < el.Inputs.Count; i++)
            {
                var port = el.Inputs[i];
                var output = port.ConnectedPipe?.ConnectedOutput;
                _sb.Append("|in:").Append(port.ParentIndex).Append(':');
                if (output != null)
                    _sb.Append(output.Parent?.Guid).Append(':').Append(output.ParentIndex);
                else
                    _sb.Append(':');
            }
            for (int i = 0; i < el.Outputs.Count; i++)
            {
                var port = el.Outputs[i];
                var input = port.ConnectedPipe?.ConnectedInput;
                _sb.Append("|out:").Append(port.ParentIndex).Append(':');
                if (input != null)
                    _sb.Append(input.Parent?.Guid).Append(':').Append(input.ParentIndex);
                else
                    _sb.Append(':');
            }
            return _sb.ToString();
        }

        private string Fingerprint(FlowElement el)
        {
            _sb.Clear();
            _sb.Append(el.Position.x).Append(',').Append(el.Position.y)
               .Append('|').Append(el.StackSize)
               .Append('|').Append(el.Mirrored)
               .Append('|').Append(el.Inputs.Count)
               .Append('|').Append(el.Outputs.Count);
            if (el is Assets.Source.Flow.Elements.RecipeElement r)
                _sb.Append("|recipe:").Append(r.Recipe?.Identifier);
            if (el is Assets.Source.Flow.Elements.ResourceElement res)
                _sb.Append("|resource:").Append(res.Resource?.Identifier);
            if (el is Assets.Source.Flow.Elements.Forest forest)
                _sb.Append("|forest:").Append(forest.SelectedResource?.Identifier);
            if (el is Assets.Source.Flow.Elements.Filter filter)
                _sb.Append("|filter:").Append(filter.FilterType?.Identifier);
            if (el is Assets.Source.Flow.Elements.TrackSwitch sw)
                _sb.Append("|switch:").Append(sw.SwitchPosition);
            if (el is Assets.Source.Flow.Elements.Timer timer)
                _sb.Append("|timer:").Append(timer.MaxTime);
            if (el is Assets.Source.Flow.Elements.Refiner refiner)
                _sb.Append("|mana:").Append(refiner.UseMana);
            if (el is Assets.Source.Flow.Elements.Distributor distributor)
                _sb.Append("|out:").Append(distributor.OutputCount);
            if (el is Assets.Source.Flow.Elements.Collector collector)
                _sb.Append("|in:").Append(collector.InputCount);
            if (el is Assets.Source.Flow.Elements.Manifold manifold)
                _sb.Append("|in:").Append(manifold.InputCount);
            if (el is Assets.Source.Flow.Elements.Stockpile pile)
                _sb.Append("|capacity:").Append(pile.Capacity);
            if (el is Assets.Source.Flow.Elements.Armory armory)
                _sb.Append("|channel:").Append(armory.Channel).Append("|type:").Append(armory.OutputType?.Identifier);
            if (el is Assets.Source.Flow.Elements.Portal portal)
                _sb.Append("|portal:").Append(portal.Channel).Append(':').Append(portal.ChannelIndex).Append(':').Append(portal.IsOutput);
            if (el is Assets.Source.Flow.Elements.QuestBoard quest)
                _sb.Append("|quest:").Append(quest.SelectedQuest?.Quest?.Identifier);
            if (el is Assets.Source.Flow.Elements.Dungeon dung)
                _sb.Append("|dungeon:").Append(dung.CurrentDungeon?.Dungeon?.Identifier);
            if (el is Assets.Source.Flow.Elements.RequisitionOffice req)
                _sb.Append("|contract:").Append(req.SelectedContract);
            if (el is Assets.Source.Flow.Elements.Appraiser appraisal)
                _sb.Append("|appraisal:").Append(appraisal.StatAppraised).Append(':').Append(appraisal.AppraiseType).Append(':').Append(appraisal.StatAmount);
            if (el is Assets.Source.Flow.Elements.Accountant accountant)
                _sb.Append("|accountant:").Append(accountant.CurrType).Append(':').Append(accountant.AppraiseType).Append(':').Append(accountant.CurrAmount);
            if (el is Assets.Source.Flow.Elements.WarEffort war)
                _sb.Append("|war:").Append(war.WarType?.Identifier);
            if (el is Assets.Source.Flow.Elements.Outfitter outfitter)
                _sb.Append("|outfitterTimeout:").Append(outfitter.Timeout);
            return _sb.ToString();
        }

        internal void Clear()
        {
            _previous.Clear();
            _current.Clear();
            _lastPlayer = null;
            _initialized = false;
            _observers.Clear();
            _observerSnapshot = Array.Empty<Action<MachineChangeEvent>>();
        }
    }
}
