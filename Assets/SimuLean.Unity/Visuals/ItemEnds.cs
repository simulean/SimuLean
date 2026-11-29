using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>An element view whose ends are worked out from its layout instead of modelled as sockets (a paced line:
    /// its first and last pitch): where an item's bottom is when the element takes it in and when it lets it go, in world
    /// space. A reaction's <c>Exit</c> and a ride-in onto it use them when the element has no <c>EntrySocket</c> /
    /// <c>ExitSocket</c> of its own. Read only.</summary>
    public interface IItemEnds
    {
        Vector3 TakeWorld();
        Vector3 ReleaseWorld();
    }
}
