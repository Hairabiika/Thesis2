using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace Mag
{
    public class Diagnostics
    {
        private readonly ConcurrentDictionary<ushort, PduDiag> _perPdu = new(); //PDU dictionary
        public bool SecOCOff { get; set; } = false; // track security state globally
        public record PduDiag(ushort PduId)
        {
            public int Ok; public int MacMismatch; public int Stale; public int NotSync; public int SecurityOff; public int LastSessionIndex;
            public override string ToString() =>
                $"PDU {PduId}: OK={Ok} MAC={MacMismatch} STALE={Stale} NSYNC={NotSync} SECOFF={SecurityOff} SI={LastSessionIndex}";
        }

        public void OnVerified(ushort pduId, VerificationResult verificationResult, bool secOff = false, int sessionIndex = -1)
        {
            var currentPDU = _perPdu.GetOrAdd(pduId, id => new PduDiag(id)); // checks the dicitonary for the current PDU - adds it if it is not there
            
            if (verificationResult.Ok) 
            {
                currentPDU.Ok++; //checks if it is verified, if not goes to else and adds +1 to the diagnostic
            }

            else
            {
                if (verificationResult.Status.HasFlag(VerificationStatus.MacMismatch)) currentPDU.MacMismatch++;
                if (verificationResult.Status.HasFlag(VerificationStatus.StaleFreshness)) currentPDU.Stale++;
                if (verificationResult.Status.HasFlag(VerificationStatus.NotSynchronized)) currentPDU.NotSync++;
                if (verificationResult.Status.HasFlag(VerificationStatus.SecurityOff)) currentPDU.SecurityOff++;
            }

            if (secOff) currentPDU.SecurityOff++;
            if (sessionIndex >= 0) currentPDU.LastSessionIndex = sessionIndex;
        }

        public string Snapshot() //prints the diagnostic
        {
            var lines = _perPdu.Values.OrderBy(v => v.PduId).Select(v => v.ToString());
            var summary = $"SecOCOff: {SecOCOff}";
            return string.Join(Environment.NewLine, lines);
        }
    }
}