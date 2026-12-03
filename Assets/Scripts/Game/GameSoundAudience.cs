using Unity.Netcode;
using UnityEngine;

/// <summary>ゲーム内で音を聞ける相手です。音の位置や再生形式とは独立しています。</summary>
public enum ESoundAudience
{
	[InspectorName("全員 (観戦者を含む)")] Everyone,
	[InspectorName("本人のみ")] LocalOnly,
	[InspectorName("本人以外 (観戦者を含む)")] OthersOnly,
	[InspectorName("味方 (本人を含む)")] TeamOnly,
	[InspectorName("敵チームのみ")] EnemyOnly
}

internal static class GameSoundAudience
{
	internal static bool Includes(ESoundAudience audience, bool self, ETeamType actor, ETeamType listener)
	{
		bool teamsKnown = (actor == ETeamType.Red || actor == ETeamType.Blue) &&
			(listener == ETeamType.Red || listener == ETeamType.Blue);
		switch (audience)
		{
			case ESoundAudience.LocalOnly: return self;
			case ESoundAudience.OthersOnly: return !self;
			case ESoundAudience.TeamOnly: return self || (teamsKnown && actor == listener);
			case ESoundAudience.EnemyOnly: return !self && teamsKnown && actor != listener;
			default: return true;
		}
	}

	internal static bool CanHear(ESoundAudience audience, ulong actorId, ETeamType actorTeam)
	{
		var network = NetworkManager.Singleton;
		if (network == null || !network.IsClient) return false;
		var team = ETeamType.None;
		if (audience == ESoundAudience.TeamOnly || audience == ESoundAudience.EnemyOnly)
		{
			var player = network.LocalClient?.PlayerObject;
			if (player != null && player.TryGetComponent(out PlayerNetworkProfile profile)) team = profile.Team;
		}
		return Includes(audience, network.LocalClientId == actorId, actorTeam, team);
	}
}
