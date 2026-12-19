// Steam build: the toolkit's components implement Unity's and the game's UI interfaces directly. On IL2CPP those
// interfaces are generated classes, so Runtime/Il2Cpp/Injected.cs lists them for ClassInjector instead.
using UnityEngine.EventSystems;

namespace ModdingToolkit
{
    internal sealed partial class KitRowPress : ISubmitHandler, IPointerClickHandler { }
    internal sealed partial class KitRowHover : IPointerEnterHandler, IPointerExitHandler { }
    internal sealed partial class KitScroll : IUIRightMove { }
    internal sealed partial class ModButtonHook : ISelectHandler, IUIMove { }
}
