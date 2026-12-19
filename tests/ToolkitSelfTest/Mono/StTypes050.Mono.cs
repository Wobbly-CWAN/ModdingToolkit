// Steam: the 0.5.0 UI handler implements the interface itself. On Game Pass, ModInterop.Register<St5Submit>(typeof(ISubmitHandler))
// gives the IL2CPP class the interface instead (SelfTest050.cs).
using UnityEngine.EventSystems;

namespace ToolkitSelfTest
{
    internal sealed partial class St5Submit : ISubmitHandler { }
}
