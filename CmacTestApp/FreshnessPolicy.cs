namespace Mag
{
    public sealed class FreshnessPolicy
    {
        private const int Window = 20; // accept small reordering within window
        private const int Modulus = 1 << 16;
        private int _last = -1;        // -1 means unsynchronized

        public bool IsSynchronized => _last >= 0;

        public (bool accept, VerificationStatus status) Accept(byte[] freshnessBE)
        {
            if (freshnessBE == null || freshnessBE.Length != 2)
                return (false, VerificationStatus.StaleFreshness);
        
            int value = (freshnessBE[0] << 8) | freshnessBE[1];
            if (_last < 0)
            {
                _last = value;
                return (true, VerificationStatus.NotSynchronized);
            }
        
            int diff = (value - _last + Modulus) % Modulus;
            if (diff == 0) 
                return (false, VerificationStatus.StaleFreshness);
            
            // Accept if within window OR wrapped around
            if (diff <= Window || diff >= Modulus - Window)
            {
                _last = value;
                return (true, VerificationStatus.Ok);
            }
            
            return (false, VerificationStatus.NotSynchronized);
        }

        public void Reset() => _last = -1;
    }
}