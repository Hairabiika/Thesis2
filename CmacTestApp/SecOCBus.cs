using System.Collections.Concurrent;

namespace Mag
{
     public interface IMessageBus
    {
        void Enqueue(SecOCMessage msg);
        bool TryDequeue(out SecOCMessage msg);
    }

    public class SecOCBus : IMessageBus
    {
        private readonly ConcurrentQueue<SecOCMessage> queue = new();

        public void Enqueue(SecOCMessage msg) => queue.Enqueue(msg);

        public bool TryDequeue(out SecOCMessage msg) => queue.TryDequeue(out msg);
    }
}
