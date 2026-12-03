using System;
using Unity.Netcode;

/// <summary>音を聞ける相手を独立したビットで指定します。</summary>
[Flags]
public enum ESoundAudience
{
	None = 0,
	Self = 1,
	Teammates = 2,
	Opponents = 4,
	Spectators = 8,
	Everyone = Self | Teammates | Opponents | Spectators
}

// 旧GameSoundBankアセットの整数値を維持するための型です。
internal enum ELegacySoundAudience
{
	Everyone = 0,
	LocalOnly = 1,
	OthersOnly = 2,
	TeamOnly = 3,
	EnemyOnly = 4
}

internal static class GameSoundAudience
{
	internal static ESoundAudience ConvertLegacy(ELegacySoundAudience legacy)
	{
		switch (legacy)
		{
			case ELegacySoundAudience.LocalOnly: return ESoundAudience.Self;
			case ELegacySoundAudience.OthersOnly: return ESoundAudience.Teammates | ESoundAudience.Opponents | ESoundAudience.Spectators;
			case ELegacySoundAudience.TeamOnly: return ESoundAudience.Self | ESoundAudience.Teammates;
			case ELegacySoundAudience.EnemyOnly: return ESoundAudience.Opponents;
			default: return ESoundAudience.Everyone;
		}
	}

	internal static bool Includes(ESoundAudience audience, bool self, ETeamType actor, ETeamType listener)
	{
		if (self) return (audience & ESoundAudience.Self) != 0;
		if (listener == ETeamType.Spectator) return (audience & ESoundAudience.Spectators) != 0;
		bool teamsKnown = (actor == ETeamType.Red || actor == ETeamType.Blue) &&
			(listener == ETeamType.Red || listener == ETeamType.Blue);
		if (!teamsKnown)
		{
			var others = ESoundAudience.Teammates | ESoundAudience.Opponents | ESoundAudience.Spectators;
			return (audience & others) == others;
		}
		return (audience & (actor == listener ? ESoundAudience.Teammates : ESoundAudience.Opponents)) != 0;
	}

	private static PlayerNetworkProfile m_LocalProfile;
	private static NetworkObject m_LocalObject;

	internal static bool CanHear(ESoundAudience audience, ulong actorId, ETeamType actorTeam)
	{
		var network = NetworkManager.Singleton;
		if (network == null || !network.IsClient) return false;
		if (audience == ESoundAudience.None) return false;
		if (network.LocalClientId == actorId) return (audience & ESoundAudience.Self) != 0;
		if (audience == ESoundAudience.Everyone) return true;
		var player = network.LocalClient?.PlayerObject;
		if (player != m_LocalObject)
		{
			m_LocalObject = player;
			m_LocalProfile = player != null ? player.GetComponent<PlayerNetworkProfile>() : null;
		}
		var team = m_LocalProfile != null ? m_LocalProfile.Team : ETeamType.None;
		if (team != ETeamType.Red && team != ETeamType.Blue && SpectatorDisplayManager.IsLocalSpectator)
		{
			team = ETeamType.Spectator;
		}
		return Includes(audience, false, actorTeam, team);
	}

	/// <summary>発生者のいない試合共通音を、プレイヤーと観戦者に分けて判定します。</summary>
	internal static bool CanHearGlobal(ESoundAudience audience)
	{
		var network = NetworkManager.Singleton;
		if (network == null || !network.IsClient || audience == ESoundAudience.None)
		{
			return false;
		}
		if (audience == ESoundAudience.Everyone)
		{
			return true;
		}
		var player = network.LocalClient?.PlayerObject;
		if (player != m_LocalObject)
		{
			m_LocalObject = player;
			m_LocalProfile = player != null ? player.GetComponent<PlayerNetworkProfile>() : null;
		}
		ETeamType team = m_LocalProfile != null ? m_LocalProfile.Team : ETeamType.None;
		bool spectator = team == ETeamType.Spectator ||
			(team != ETeamType.Red && team != ETeamType.Blue && SpectatorDisplayManager.IsLocalSpectator);
		ESoundAudience target = spectator ? ESoundAudience.Spectators :
			ESoundAudience.Self | ESoundAudience.Teammates | ESoundAudience.Opponents;
		return (audience & target) != 0;
	}
}
