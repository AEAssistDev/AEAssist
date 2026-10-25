using Dalamud.Game.ClientState.Buddy;
using Dalamud.Plugin.Services;

namespace AEAssist4.Simulator.DalamudMock;

// IBuddyList 的模拟实现。
public class MockBuddyList : IBuddyList
{
    public int Length => 0;
    public int Count => 0;
    public IBuddyMember? CompanionBuddy => null;
    public IBuddyMember? PetBuddy => null;
    public IBuddyMember? this[int index] => null;

    public nint GetCompanionBuddyMemberAddress() => nint.Zero;
    public nint GetPetBuddyMemberAddress() => nint.Zero;
    public nint GetBattleBuddyMemberAddress(int index) => nint.Zero;
    public IBuddyMember? CreateBuddyMemberReference(nint address) => null;

    public IEnumerator<IBuddyMember> GetEnumerator() => Enumerable.Empty<IBuddyMember>().GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
