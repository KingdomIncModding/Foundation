using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.EventSystems;

namespace KingdomFoundation.Api
{
    internal sealed class FoundationRuntimeService : IFoundationRuntimeService
    {
        readonly List<global::KingdomFoundation.Api.FoundationRuntimeServiceRegistration> callbacks = new List<global::KingdomFoundation.Api.FoundationRuntimeServiceRegistration>();
        global::KingdomFoundation.Api.FoundationRuntimeServiceRegistration[] snapshot = Array.Empty<global::KingdomFoundation.Api.FoundationRuntimeServiceRegistration>();
        bool hasShortcuts;

        public IReadOnlyDictionary<string, int> RegistrationCounts => callbacks.Where(x => x.Active).GroupBy(x => x.ModId).ToDictionary(x => x.Key, x => x.Count());

        private void RebuildSnapshot()
        {
            if (callbacks.Count == 0)
            {
                snapshot = Array.Empty<global::KingdomFoundation.Api.FoundationRuntimeServiceRegistration>();
                hasShortcuts = false;
                return;
            }
            snapshot = callbacks.ToArray();
            bool anyShortcut = false;
            for (int i = 0; i < snapshot.Length; i++)
            {
                if (snapshot[i].Active && snapshot[i].Shortcut != null)
                {
                    anyShortcut = true;
                    break;
                }
            }
            hasShortcuts = anyShortcut;
        }

        static void Validate(string modId)
        {
            if (string.IsNullOrWhiteSpace(modId))
                throw new ArgumentException("Mod GUID required.", nameof(modId));
        }

        public IDisposable EachFrame(string modId, Action<float> callback)
        {
            Validate(modId);
            if (callback == null)
                throw new ArgumentNullException(nameof(callback));
            global::KingdomFoundation.Api.FoundationRuntimeServiceRegistration reg = new global::KingdomFoundation.Api.FoundationRuntimeServiceRegistration
            {
                Owner = this,
                ModId = modId,
                Frame = callback
            };
            callbacks.Add(reg);
            RebuildSnapshot();
            return reg;
        }

        public IDisposable KeyPressed(string modId, Key key, Action callback, bool allowWhileTyping = false)
        {
            Validate(modId);
            if (callback == null)
                throw new ArgumentNullException(nameof(callback));
            if (key == Key.None)
                throw new ArgumentOutOfRangeException(nameof(key));
            global::KingdomFoundation.Api.FoundationRuntimeServiceRegistration reg = new global::KingdomFoundation.Api.FoundationRuntimeServiceRegistration
            {
                Owner = this,
                ModId = modId,
                Key = key,
                Shortcut = callback,
                AllowWhileTyping = allowWhileTyping
            };
            callbacks.Add(reg);
            RebuildSnapshot();
            return reg;
        }

        internal void Remove(global::KingdomFoundation.Api.FoundationRuntimeServiceRegistration reg)
        {
            reg.Active = false;
            callbacks.Remove(reg);
            RebuildSnapshot();
        }

        static bool Typing()
        {
            var selected = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
            if (!selected)
                return false;
            return selected.GetComponent<UnityEngine.UI.InputField>() != null || selected.GetComponent<TMPro.TMP_InputField>() != null;
        }

        internal void Tick(float delta)
        {
            var current = snapshot;
            if (current.Length == 0)
                return;
            var keyboard = hasShortcuts ? Keyboard.current : null;
            bool typingChecked = false;
            bool typing = false;
            for (int i = 0; i < current.Length; i++)
            {
                var reg = current[i];
                if (!reg.Active)
                    continue;
                try
                {
                    if (reg.Frame != null)
                        reg.Frame(delta);
                    if (reg.Shortcut != null && keyboard != null && keyboard[reg.Key].wasPressedThisFrame)
                    {
                        if (!reg.AllowWhileTyping)
                        {
                            if (!typingChecked)
                            {
                                typing = Typing();
                                typingChecked = true;
                            }
                            if (typing)
                                continue;
                        }
                        reg.Shortcut();
                    }
                }
                catch (Exception ex)
                {
                    FoundationApi.Report(new InvalidOperationException("Runtime callback failed for mod " + reg.ModId, ex));
                }
            }
        }
    }
}
