using System;
using System.Collections.Generic;

// Unity runs the bounce callbacks on the main thread. Count reservations before
// instantiating, since spawning an item can synchronously invoke other callbacks.
internal sealed class DuckGroups<T> where T : class
{
    internal const int DefaultLimit = 12;

    internal sealed class Group
    {
        internal int Count = 1;
    }

    private readonly Dictionary<T, Group> members = new Dictionary<T, Group>();
    private readonly List<T> destroyed = new List<T>();

    internal bool TryReserve(T source, int limit, Predicate<T> isDestroyed, out Group group)
    {
        foreach (var member in members.Keys)
            if (isDestroyed(member))
                destroyed.Add(member);

        foreach (var member in destroyed)
        {
            members[member].Count--;
            members.Remove(member);
        }
        destroyed.Clear();

        if (!members.TryGetValue(source, out group))
        {
            group = new Group();
            members.Add(source, group);
        }

        if (group.Count >= limit)
            return false;

        group.Count++;
        return true;
    }

    internal void Register(T copy, Group group)
    {
        members.Add(copy, group);
    }

    internal void Cancel(Group group)
    {
        group.Count--;
    }

    internal void Reset()
    {
        members.Clear();
    }
}
