using System.Text;
using TMPro;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 観戦カメラ画面上にカメラ種別やボール保持チームなどの戦況テロップを表示する中継UIコントローラー。
/// </summary>
public class SpectatorOverlayUIController : MonoBehaviour
{
	private enum EPossessionDisplayKind
	{
		None,
		Replay,
		Cutscene,
		FreeBall,
		HeldWithProfile,
		HeldUnknown
	}

	[Header("テロップUI参照")]
	[SerializeField] private TMP_Text m_CameraShotText;
	[SerializeField] private TMP_Text m_PossessionText;

	[Header("ディレクター参照(未設定時は自動検索)")]
	[SerializeField] private SpectatorCameraDirector m_CameraDirector;

	private BallController m_CachedBall;
	private string m_LastShotName;
	private EPossessionDisplayKind m_LastPossessionKind = EPossessionDisplayKind.None;
	private ulong m_CachedHolderClientId = ulong.MaxValue;
	private PlayerNetworkProfile m_CachedHolderProfile;
	private ETeamType m_LastHolderTeam = ETeamType.None;
	private string m_LastHolderName;
	private readonly StringBuilder m_ShotTextBuilder = new StringBuilder(32);

	private void Awake()
	{
		if (m_CameraDirector == null)
		{
			m_CameraDirector = FindFirstObjectByType<SpectatorCameraDirector>();
		}
	}

	private void OnEnable()
	{
		if (m_CameraDirector != null)
		{
			m_CameraDirector.OnCameraShotChanged += HandleCameraShotChanged;
			UpdateCameraShotText(m_CameraDirector.CurrentShotName);
		}

		m_LastPossessionKind = EPossessionDisplayKind.None;
	}

	private void OnDisable()
	{
		if (m_CameraDirector != null)
		{
			m_CameraDirector.OnCameraShotChanged -= HandleCameraShotChanged;
		}
	}

	private void Update()
	{
		UpdatePossessionDisplay();
	}

	private void HandleCameraShotChanged(SpectatorCameraDirector.ECameraShotType shotType, string shotName)
	{
		UpdateCameraShotText(shotName);
	}

	private void UpdateCameraShotText(string shotName)
	{
		if (m_CameraShotText == null || m_LastShotName == shotName)
		{
			return;
		}

		m_LastShotName = shotName;
		m_ShotTextBuilder.Clear();
		m_ShotTextBuilder.Append("• ").Append(shotName);
		m_CameraShotText.SetText(m_ShotTextBuilder);
	}

	private void UpdatePossessionDisplay()
	{
		if (m_PossessionText == null) return;

		if (ReplayPlayer.IsReplayActive)
		{
			if (m_LastPossessionKind != EPossessionDisplayKind.Replay)
			{
				m_LastPossessionKind = EPossessionDisplayKind.Replay;
				m_PossessionText.text = "<color=#FFCC44>GOAL REPLAY</color>";
			}
			return;
		}

		if (OpeningCutscenePlayer.IsCutsceneActive)
		{
			if (m_LastPossessionKind != EPossessionDisplayKind.Cutscene)
			{
				m_LastPossessionKind = EPossessionDisplayKind.Cutscene;
				m_PossessionText.text = "<color=#88DDFF>STAGE INTRO</color>";
			}
			return;
		}

		if (m_CachedBall == null)
		{
			m_CachedBall = FindFirstObjectByType<BallController>();
		}

		if (m_CachedBall == null || !m_CachedBall.HasHolder)
		{
			if (m_LastPossessionKind != EPossessionDisplayKind.FreeBall)
			{
				m_LastPossessionKind = EPossessionDisplayKind.FreeBall;
				m_PossessionText.text = "<color=#CCCCCC>FREE BALL</color>";
			}
			return;
		}

		ulong holderId = m_CachedBall.CurrentHolderId;
		PlayerNetworkProfile profile = ResolveHolderProfile(holderId);
		if (profile != null)
		{
			ETeamType team = profile.Team;
			string playerName = profile.PlayerName;
			if (m_LastPossessionKind == EPossessionDisplayKind.HeldWithProfile &&
				m_CachedHolderClientId == holderId &&
				m_LastHolderTeam == team &&
				m_LastHolderName == playerName)
			{
				return;
			}

			m_LastPossessionKind = EPossessionDisplayKind.HeldWithProfile;
			m_LastHolderTeam = team;
			m_LastHolderName = playerName;

			string colorTag = team == ETeamType.Red ? "#FF5555" : (team == ETeamType.Blue ? "#5588FF" : "#FFFFFF");
			string teamName = team == ETeamType.Red ? "RED" : (team == ETeamType.Blue ? "BLUE" : "UNKNOWN");
			m_PossessionText.text = $"<color={colorTag}>{teamName} BALL ({playerName})</color>";
			return;
		}

		if (m_LastPossessionKind != EPossessionDisplayKind.HeldUnknown)
		{
			m_LastPossessionKind = EPossessionDisplayKind.HeldUnknown;
			m_PossessionText.text = "<color=#FFFF55>BALL HELD</color>";
		}
	}

	private PlayerNetworkProfile ResolveHolderProfile(ulong holderId)
	{
		if (m_CachedHolderClientId == holderId && m_CachedHolderProfile != null)
		{
			return m_CachedHolderProfile;
		}

		m_CachedHolderClientId = holderId;
		m_CachedHolderProfile = null;

		if (NetworkManager.Singleton != null &&
			NetworkManager.Singleton.ConnectedClients.TryGetValue(holderId, out NetworkClient client) &&
			client.PlayerObject != null &&
			client.PlayerObject.TryGetComponent(out PlayerNetworkProfile profile))
		{
			m_CachedHolderProfile = profile;
		}

		return m_CachedHolderProfile;
	}
}
