using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;

namespace Mag
{
    public record NetworkParams(
        double Drop = 0.05,
        double Duplicate = 0.05,
        int MaxDelayMs = 120,
        double Reorder = 0.10,
        double AttackBitFlip = 0.05,
        double AttackReplacePayload = 0.05,
        double AttackOldFreshness = 0.05,
        double AttackMacMismatch = 0.05 // explicit MAC-mismatch probability
    );

    internal sealed class Scheduled
    {
        public required SecOCMessage Msg { get; init; }
        public required DateTime Due { get; init; }
    }

    public class NetworkSimulator
{
    private readonly List<Scheduled> _pending = new();
    private readonly NetworkParams _params;
    private readonly IMessageBus _bus;
    private readonly Random _rng = new();

    public List<SecOCMessage>? ReplayMessages { get; set; } // Optional replay
    public bool Enabled { get; set; } = true;

    public int CountBitFlip { get; private set; }
    public int CountReplacePayload { get; private set; }
    public int CountOldFreshness { get; private set; }
    public int CountMacMismatch { get; private set; }

    public NetworkSimulator(IMessageBus bus, NetworkParams parameters)
    {
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _params = parameters;
    }

    public void Inject(SecOCMessage msg)
    {
        if (!Enabled)
        {
            _bus.Enqueue(msg);
            return;
        }

        // Drop probability
        if (RandomChance(_params.Drop))
        {
            Log($"[NETWORK] DROP: PDUs {string.Join(",", msg.DestPdus)}");
            return;
        }

        // Apply all attacks
        var mutated = ApplyAttacks(msg);

        // Schedule delivery with delay
        Schedule(mutated);

        // Handle duplicates
        if (RandomChance(_params.Duplicate))
        {
            Schedule(Clone(mutated));
            Log($"[NETWORK] DUPLICATE scheduled for PDUs {string.Join(",", mutated.DestPdus)}");
        }
    }

    private SecOCMessage ApplyAttacks(SecOCMessage msg)
    {
        var result = msg;

        if (RandomChance(_params.AttackBitFlip)) result = BitFlip(result);
        if (RandomChance(_params.AttackReplacePayload)) result = ReplacePayload(result);
        if (RandomChance(_params.AttackOldFreshness)) result = OldFreshness(result);
        if (RandomChance(_params.AttackMacMismatch)) result = MutateForMacMismatch(result);

        // Occasionally inject old replayed messages (NSYNC)
        if (ReplayMessages != null && ReplayMessages.Count > 0 && RandomChance(0.02))
        {
            int idx = _rng.Next(0, Math.Max(1, ReplayMessages.Count / 2));
            var oldMsg = ReplayMessages[idx];
            Log($"[NSYNC] Injecting old message from replay set (idx={idx}) for PDUs {string.Join(",", oldMsg.DestPdus)}");
            return Clone(oldMsg);
        }

        return result;
    }

        private SecOCMessage BitFlip(SecOCMessage msg)
        {
            CountBitFlip++;
            var payload = (byte[])msg.Payload.Clone();
            if (payload.Length > 0)
                payload[_rng.Next(payload.Length)] ^= (byte)(1 << _rng.Next(0, 8));

            Log($"[ATTACK] BitFlip on PDUs {string.Join(",", msg.DestPdus)}");
            return new SecOCMessage(msg.ChannelId, msg.DestPdus.ToList(),
                payload, (byte[])msg.Freshness.Clone(), (byte[])msg.Mac.Clone(), msg.SessionIndex);
        }

        private SecOCMessage ReplacePayload(SecOCMessage msg)
        {
            CountReplacePayload++;
            var payload = new byte[msg.Payload.Length];
            _rng.NextBytes(payload);

            Log($"[ATTACK] ReplacePayload on PDUs {string.Join(",", msg.DestPdus)}");
            return new SecOCMessage(msg.ChannelId, msg.DestPdus.ToList(),
                payload, (byte[])msg.Freshness.Clone(), (byte[])msg.Mac.Clone(), msg.SessionIndex);
        }

        private SecOCMessage OldFreshness(SecOCMessage msg)
        {
            CountOldFreshness++;
            var freshness = (byte[])msg.Freshness.Clone();
            int value = (freshness[0] << 8) | freshness[1];
            int decrement = 1 + _rng.Next(5);
            int newValue = (value - decrement + 65536) % 65536;
            freshness[0] = (byte)(newValue >> 8);
            freshness[1] = (byte)(newValue & 0xFF);

            Log($"[ATTACK] OldFreshness on PDUs {string.Join(",", msg.DestPdus)} (new={newValue})");
            return new SecOCMessage(msg.ChannelId, msg.DestPdus.ToList(),
                (byte[])msg.Payload.Clone(), freshness, (byte[])msg.Mac.Clone(), msg.SessionIndex);
        }

        private SecOCMessage MutateForMacMismatch(SecOCMessage msg)
        {
            CountMacMismatch++;
            var payload = (byte[])msg.Payload.Clone();
            var freshness = (byte[])msg.Freshness.Clone();
            var mac = (byte[])msg.Mac.Clone();

            // Flip a bit in the MAC only
            if (mac.Length > 0)
            {
                int idx = _rng.Next(mac.Length);
                mac[idx] ^= (byte)(1 << _rng.Next(0, 8));
            }

            Log($"[ATTACK] MACOnly mutation on PDUs {string.Join(",", msg.DestPdus)}");

            return new SecOCMessage(
                msg.ChannelId,
                msg.DestPdus.ToList(),
                payload,
                freshness,
                mac,
                msg.SessionIndex
            );
        }

        private void Schedule(SecOCMessage msg)
        {
            int delay = _rng.Next(_params.MaxDelayMs + 1);
            _pending.Add(new Scheduled { Msg = msg, Due = DateTime.Now.AddMilliseconds(delay) });
        }

        public void Tick()
        {
            if (!Enabled) return;

            if (_pending.Count > 1 && RandomChance(_params.Reorder))
            {
                int i = _rng.Next(_pending.Count);
                int j = _rng.Next(_pending.Count);
                (_pending[i], _pending[j]) = (_pending[j], _pending[i]);
                Log("[NETWORK] Reordered pending messages");
            }

            var now = DateTime.Now;
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                if (_pending[i].Due <= now)
                {
                    _bus.Enqueue(_pending[i].Msg);
                    _pending.RemoveAt(i);
                }
            }
        }

        private SecOCMessage Clone(SecOCMessage msg) =>
            new SecOCMessage(msg.ChannelId, msg.DestPdus.ToList(),
                (byte[])msg.Payload.Clone(), (byte[])msg.Freshness.Clone(),
                (byte[])msg.Mac.Clone(), msg.SessionIndex);

        private bool RandomChance(double probability)
            => RandomNumberGenerator.GetInt32(0, 1000000) < (int)(probability * 1000000);

        private void Log(string s) => Logger.Log(s);
    }
}