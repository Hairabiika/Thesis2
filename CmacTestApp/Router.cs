using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace Mag
{
    public class Router
    {
        private readonly IMessageBus _bus;
        private readonly ConcurrentDictionary<ushort, List<Action<SecOCMessage>>> _subscribers = new();

        public Router(IMessageBus bus)
        {
            _bus = bus;
        }

        /// <summary>
        /// Subscribe a handler to a single PDU.
        /// </summary>
        public void Subscribe(ushort pduId, Action<SecOCMessage> handler)
        {
            _subscribers.AddOrUpdate(
                pduId,
                _ => new List<Action<SecOCMessage>> { handler },
                (_, existing) =>
                {
                    if (!existing.Contains(handler))
                        existing.Add(handler);
                    return existing;
                });

            Logger.Log($"Subscribed to PDU {pduId} (Total subscriptions: {_subscribers.Count})");
        }

        /// <summary>
        /// Subscribe a handler to multiple PDUs.
        /// </summary>
        public void Subscribe(IEnumerable<ushort> pduIds, Action<SecOCMessage> handler)
        {
            foreach (var pduId in pduIds)
            {
                Subscribe(pduId, handler);
            }
        }

        /// <summary>
        /// Attempts to route a single message from the bus to its subscribers.
        /// </summary>
        public bool TryRouteOne()
        {
            if (!_bus.TryDequeue(out var msg))
                return false;

            if (msg.DestPdus == null || msg.DestPdus.Count == 0)
            {
                Logger.Log("WARNING: Message received with no destination PDUs");
                return true; // message consumed, nothing to route
            }

            foreach (var pdu in msg.DestPdus)
            {
                if (_subscribers.TryGetValue(pdu, out var handlers))
                {
                    foreach (var h in handlers)
                    {
                        try
                        {
                            h(msg);
                        }
                        catch (Exception ex)
                        {
                            Logger.Log($"ERROR: Handler for PDU {pdu} threw exception: {ex.Message}");
                        }
                    }
                }
                else
                {
                    Logger.Log($"WARNING: PDU {pdu} not subscribed (message dropped)");
                }
            }

            return true;
        }

        public bool IsSubscribed(ushort pduId)
        {
            return _subscribers.ContainsKey(pduId);
        }
    }
}
