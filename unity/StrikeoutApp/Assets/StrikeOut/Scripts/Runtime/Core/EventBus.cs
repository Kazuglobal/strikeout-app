using System;
using System.Collections.Generic;

namespace StrikeOut.Core
{
    /// <summary>
    /// 型付き同期 pub/sub。メインスレッド専用 (スレッド越えは IHitSource.Pump で吸収する契約)。
    /// Publish は登録時点の購読者スナップショットに対して即時同期配送する (配送中の購読変更に安全)。
    /// </summary>
    public sealed class EventBus
    {
        private readonly Dictionary<Type, List<Delegate>> _subs = new();

        /// <summary>購読を登録し、解除用の IDisposable を返す。</summary>
        public IDisposable Subscribe<T>(Action<T> handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            if (!_subs.TryGetValue(typeof(T), out var list))
            {
                list = new List<Delegate>();
                _subs[typeof(T)] = list;
            }
            list.Add(handler);
            return new Subscription(this, typeof(T), handler);
        }

        /// <summary>イベントを即時同期配送する。ハンドラ例外は後続配送を止めず、最後にまとめて再スローする。</summary>
        public void Publish<T>(T evt)
        {
            if (!_subs.TryGetValue(typeof(T), out var list) || list.Count == 0) return;
            var snapshot = list.ToArray();
            List<Exception>? errors = null;
            foreach (var d in snapshot)
            {
                try
                {
                    ((Action<T>)d).Invoke(evt);
                }
                catch (Exception ex)
                {
                    errors ??= new List<Exception>();
                    errors.Add(ex);
                }
            }
            if (errors != null) throw new AggregateException($"EventBus.Publish<{typeof(T).Name}> でハンドラ例外", errors);
        }

        private void Unsubscribe(Type t, Delegate handler)
        {
            if (_subs.TryGetValue(t, out var list)) list.Remove(handler);
        }

        private sealed class Subscription : IDisposable
        {
            private EventBus? _bus;
            private readonly Type _type;
            private readonly Delegate _handler;

            public Subscription(EventBus bus, Type type, Delegate handler)
            {
                _bus = bus; _type = type; _handler = handler;
            }

            public void Dispose()
            {
                _bus?.Unsubscribe(_type, _handler);
                _bus = null;
            }
        }
    }
}
