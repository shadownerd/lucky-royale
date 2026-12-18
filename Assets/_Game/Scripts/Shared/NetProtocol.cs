namespace Game.Shared
{
    /// <summary>
    /// The version of what client and server send each other. Netcode puts it in the hash a client
    /// presents when it connects, and the server drops a client whose hash differs, so a build
    /// from older code is turned away at the door instead of failing on every state update
    /// ("Reading past the end of the buffer", 2026-11-10, new editor against an old VPS build).
    ///
    /// Bump it in the same commit as any change to synced data: a NetworkVariable added, removed
    /// or retyped, an RPC signature, a struct that goes over the wire. Then client and server
    /// both need a new build.
    /// </summary>
    public static class NetProtocol
    {
        public const ushort Version = 11; // 11: nothing new on the wire, but 20 outfits in a new order where there were 6 (the index is wrapped by the count, and prices go by index, so both sides must have the same list); 10: nothing new on the wire, but the rules changed on both sides (weapon run speed factors move the owner, the hit box and rock flight are judged by the server), so builds from before must not mix with these; 9: typed names (PlayerAvatar.NameA–C, IdentifyRpc with the name); 8: wallets (PlayerAvatar.IdentifyRpc); 7: chests take time to open (PlayerAvatar.OpeningSince, OpeningChest, OpenChestRpc(bool)); 6: chests and cash (MatchState.Chest0–9, Pile0–7, PlayerAvatar.Money, Banked, OpenChestRpc, CashRpc); 5: power-up pads (MatchState.Pad0–4, PlayerAvatar.Shield, PowerUp); 4: outfits (PlayerAvatar.OutfitIndex); 3: lobby on the menu street (names, lobby bots, max players); 2: the 200 m map
    }
}
