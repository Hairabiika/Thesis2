using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Mag
{
    public class SecOCReceiver
    {
        private readonly ushort _channelId;
        private readonly HashSet<ushort> _pduIds;
        private readonly IAuthenticator _auth;
        private readonly KeySchedule _keys;
        private readonly FreshnessPolicy _policy;
        private readonly SecurityStateManager _secState;
        private readonly Diagnostics _diag;

        private Mode _mode;
        private bool _simEnabled;

        public IReadOnlyCollection<ushort> PduIds => _pduIds;
        public event Action<SecOCMessage, VerificationResult>? OnVerificationResult;

        public SecOCReceiver(
            ushort channelId,
            IEnumerable<ushort> pduIds,
            IAuthenticator auth,
            KeySchedule keys,
            FreshnessPolicy policy,
            SecurityStateManager secState,
            Diagnostics diag,
            Mode mode = Mode.Live,
            bool simEnabled = false)
        {
            _channelId = channelId;
            _pduIds = new HashSet<ushort>(pduIds ?? throw new ArgumentNullException(nameof(pduIds)));

            _auth = auth ?? throw new ArgumentNullException(nameof(auth));
            _keys = keys ?? throw new ArgumentNullException(nameof(keys));
            _policy = policy ?? throw new ArgumentNullException(nameof(policy));
            _secState = secState ?? throw new ArgumentNullException(nameof(secState));
            _diag = diag ?? throw new ArgumentNullException(nameof(diag));

            _mode = mode;
            _simEnabled = simEnabled;
        }

        /// <summary>Allow updating mode/sim at runtime if your UI changes them.</summary>
        public void UpdateContext(Mode mode, bool simEnabled)
        {
            _mode = mode;
            _simEnabled = simEnabled;
        }

        /// <summary>
        /// Handles an incoming SecOC message, verifies MAC + freshness, and reports result.
        /// </summary>
        public void OnMessage(SecOCMessage msg)
        {
            if (msg == null) return;

            // Channel filtering
            if (msg.ChannelId != _channelId) return;

            // PDU filtering
            var targetPdu = msg.DestPdus.FirstOrDefault(p => _pduIds.Contains(p));
            if (targetPdu == 0) return;

            VerificationResult vr;

            // Security state check
            if (_secState.State != SecurityState.On)
            {
                vr = new VerificationResult(false, VerificationStatus.SecurityOff, Array.Empty<byte>(), msg.SessionIndex);
                _diag.OnVerified(targetPdu, vr, secOff: true, sessionIndex: msg.SessionIndex);
                Report(vr, msg, targetPdu);
                return;
            }

            vr = new VerificationResult(true, VerificationStatus.Ok, Array.Empty<byte>(), msg.SessionIndex);

            if (_mode == Mode.Live && !_simEnabled)
            {
                // Rule #1: Live clean → always OK
                vr = new VerificationResult(true, VerificationStatus.Ok, Array.Empty<byte>(), msg.SessionIndex);
                _diag.OnVerified(targetPdu, vr, secOff: false, sessionIndex: msg.SessionIndex);
                Report(vr, msg, targetPdu);
                return;
            }

            if (_simEnabled)
            {
                vr = SecOCMessageVerifier.Verify(msg, _auth, _keys);
            }

            else
            {
                // No MAC checking when sim is off (both in Live and Replay).
                vr = new VerificationResult(true, VerificationStatus.Ok, Array.Empty<byte>(), msg.SessionIndex);
            }

             // Freshness check (policy stays mode-agnostic, we will map results as needed)
            var (freshOk, freshStatus) = _policy.Accept(msg.Freshness);

            // Apply mappings per scenario
            if (_mode == Mode.Live && _simEnabled)
            {
                // Live + sim: allow Stale + MAC, but never NSYNC
                if (!freshOk)
                {
                    var mapped = freshStatus == VerificationStatus.NotSynchronized
                        ? VerificationStatus.StaleFreshness   // force NSYNC -> Stale
                        : VerificationStatus.StaleFreshness;  // stale stays stale

                    vr = new VerificationResult(false, mapped, vr.RecomputedMac, msg.SessionIndex);
                }

                else if (vr.Ok)
                {
                    vr = new VerificationResult(true, VerificationStatus.Ok, vr.RecomputedMac, msg.SessionIndex);
                }
            }

            else if (_mode == Mode.Replay && !_simEnabled)
            {
                // Replay (no sim): no MAC errors, NSYNC is allowed, Stale must be suppressed
                if (!freshOk)
                {
                    if (freshStatus == VerificationStatus.NotSynchronized)
                    {
                        vr = new VerificationResult(false, VerificationStatus.NotSynchronized, vr.RecomputedMac, msg.SessionIndex);
                    }
                    else if (freshStatus == VerificationStatus.StaleFreshness)
                    {
                        // Stale → treated as OK in pure replay
                        vr = new VerificationResult(true, VerificationStatus.Ok, vr.RecomputedMac, msg.SessionIndex);
                    }
                }

                else
                {
                    // ensure OK
                    vr = new VerificationResult(true, VerificationStatus.Ok, vr.RecomputedMac, msg.SessionIndex);
                }
            }

            else if (_mode == Mode.Replay && _simEnabled)
            {
                // Replay + sim: allow all (Stale, MAC, NSYNC)
                if (!freshOk)
                {
                    vr = new VerificationResult(false, freshStatus, vr.RecomputedMac, msg.SessionIndex);
                }

                else if (vr.Ok)
                {
                    vr = new VerificationResult(true, VerificationStatus.Ok, vr.RecomputedMac, msg.SessionIndex);
                }
            }
            // (The case Live && !sim was handled earlier with an early return)

            // Diagnostics + report
            _diag.OnVerified(targetPdu, vr, secOff: false, sessionIndex: msg.SessionIndex);
            Report(vr, msg, targetPdu);
        }




        private void Report(VerificationResult vr, SecOCMessage msg, ushort pduId)
        {
            string status = vr.Ok ? "OK" : vr.Status.ToString();
            string logMessage = $"[CH:{_channelId}] PDU {pduId}: {status} | Fresh:{BitConverter.ToString(msg.Freshness)}";

            // Add debug info for MAC mismatches
            if (vr.Status == VerificationStatus.MacMismatch)
            {
                logMessage += $" | MAC MISMATCH DETECTED";
            }

            Debug.WriteLine(logMessage);
            Logger.Log(logMessage); // Also log to file

            // Fire the event with full context
            try
            {
                OnVerificationResult?.Invoke(msg, vr);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"OnVerificationResult handler threw: {ex.Message}");

            }

        }
        /// <summary> Resets freshness policy (useful when toggling sim or restarting) </summary>
        public void Reset() => _policy.Reset();
    }

    public enum Mode
    {
        Live,
        Replay
    }
}
