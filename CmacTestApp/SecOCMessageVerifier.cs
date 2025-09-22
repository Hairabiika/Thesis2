using System.Linq;

namespace Mag
{
    public record VerificationResult(bool Ok, VerificationStatus Status, byte[] RecomputedMac, int SessionIndex);

    public static class SecOCMessageVerifier
    {
        public static VerificationResult Verify(SecOCMessage msg, IAuthenticator auth, KeySchedule keys)
        {
            if (msg == null || msg.Freshness == null || msg.Mac == null || msg.DestPdus == null)
                return new VerificationResult(false, VerificationStatus.MacMismatch, Array.Empty<byte>(), -1);

            // 1) Freshness-based session key
            uint fresh32 = (uint)((msg.Freshness[0] << 8) | msg.Freshness[1]);
            int sessionIdx = keys.SessionIndexForFreshness(fresh32);
            byte[] sessionKey = keys.DeriveSessionKey(sessionIdx);

            // 2) Compute MAC over Payload||Freshness||ChannelId||AllDestPdus
            using var stream = new MemoryStream();
            stream.Write(msg.Payload, 0, msg.Payload.Length);
            stream.Write(msg.Freshness, 0, msg.Freshness.Length);

            // Include channel and ALL destination PDUs in MAC
            stream.WriteByte((byte)(msg.ChannelId >> 8));
            stream.WriteByte((byte)(msg.ChannelId & 0xFF));
            foreach (var pdu in msg.DestPdus.OrderBy(x => x)) // Sort for deterministic order
            {
                stream.WriteByte((byte)(pdu >> 8));
                stream.WriteByte((byte)(pdu & 0xFF));
            }

            byte[] input = stream.ToArray();
            byte[] recomputed = auth.ComputeMac(sessionKey, input);

            // 3) Truncate and compare
            if (recomputed.Length < msg.Mac.Length)
                return new VerificationResult(false, VerificationStatus.MacMismatch, Array.Empty<byte>(), sessionIdx);

            byte[] recomputedTrunc = new byte[msg.Mac.Length];
            Buffer.BlockCopy(recomputed, 0, recomputedTrunc, 0, msg.Mac.Length);

            bool macOk = auth.FixedTimeEquals(recomputedTrunc, msg.Mac);
            return new VerificationResult(macOk, macOk ? VerificationStatus.Ok : VerificationStatus.MacMismatch, recomputedTrunc, sessionIdx);
        }
    }
}