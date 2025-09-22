using System;
using System.Diagnostics;

namespace Mag
{
    public class SecurityStateManager
    {
        private readonly Diagnostics _diag;
        private readonly SecOCSender _sender;

        public SecurityState State { get; private set; } = SecurityState.Off;
        
        public SecurityStateManager(Diagnostics diag, SecOCSender sender)
        {
            _diag = diag;
            _sender = sender;
        }

        public void Initialize() 
        {
            State = SecurityState.Init;
            _diag.SecOCOff = false;
        }

        public void Enable() 
        {
            State = SecurityState.On;
            _diag.SecOCOff = false;
        }

        public void Disable() 
        {
            State = SecurityState.Off;
            _diag.SecOCOff = true;
        }
    }
}