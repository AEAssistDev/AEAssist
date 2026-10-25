using AEAssist4.Simulation;
using Dalamud.Game.ClientState.Party;
using Dalamud.Plugin.Services;

namespace AEAssist4.Simulator.DalamudMock;

// IPartyList 的模拟实现：世界的队伍表里有几个人，这里就有几个。
//
// 以前这里是**空队伍**（`Length` 恒 0、索引器恒 null），而帧里的队伍分区一直是有内容的——
// 同一批事实两个答案。现在两边读同一张表：一个队伍成员就是 `WorldPartyMember`（世界的视图）。
public class MockPartyList(SimulatedCombatWorld world) : IPartyList
{
    public int Length => world.Party.Length;
    public int Count => world.Party.Length;
    public bool IsAlliance => false;
    // 队长取 1 号槽；空队伍时报 uint.MaxValue（Dalamud 用这个值表示"没有"）。
    public uint PartyLeaderIndex => world.Party.Length > 0 ? world.Party[0].Slot : uint.MaxValue;
    public long PartyId => 0;

    public IPartyMember? this[int index] => index >= 0 && index < world.Party.Length
        ? new WorldPartyMember(world, world.Party[index].ObjectId)
        : null;

    // 这三个是游戏内存里的链表地址；模拟环境没有内存，如实报 0。
    public nint GroupManagerAddress => nint.Zero;
    public nint GroupListAddress => nint.Zero;
    public nint AllianceListAddress => nint.Zero;

    public nint GetPartyMemberAddress(int index) => nint.Zero;
    public IPartyMember? CreatePartyMemberReference(nint address) => null;
    public nint GetAllianceMemberAddress(int index) => nint.Zero;
    public IPartyMember? CreateAllianceMemberReference(nint address) => null;

    public IEnumerator<IPartyMember> GetEnumerator()
    {
        for (var index = 0; index < world.Party.Length; index++)
            yield return new WorldPartyMember(world, world.Party[index].ObjectId);
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
