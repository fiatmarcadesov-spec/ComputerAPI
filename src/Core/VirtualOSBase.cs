namespace ComputerAPI
{
    /// <summary>
    /// Optional convenience base class for virtual OS implementations.
    /// </summary>
    public abstract class VirtualOSBase : IVirtualOS
    {
        public abstract OSManifest Manifest { get; }

        public virtual void OnBoot(IVirtualPC pc) { }
        public virtual void OnUpdate(IVirtualPC pc, float deltaTime) { }
        public virtual void OnGUI(IVirtualPC pc) { }
        public virtual void OnShutdown(IVirtualPC pc) { }
        public virtual void OnDisketteInserted(string diskExe, float sizeKb) { }
        public virtual void OnDisketteEjected(string diskExe) { }
    }
}
