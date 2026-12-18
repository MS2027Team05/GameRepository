using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 試合終了後のリザルト画面を制御するUIコントローラー。
/// チーム得点・勝敗結果の表示、各参加プレイヤーのモデル・カラー・名前の表示、
/// ローカルプレイヤーの個人表彰表示、およびタイトル画面・ロビーへの復帰を担当します。
/// </summary>
public class ResultUIController : MonoBehaviour
{
	[Header("スコア・勝敗UI")]
	[SerializeField] private TextMeshProUGUI m_RedScoreText;
	[SerializeField] private TextMeshProUGUI m_BlueScoreText;

	[Header("勝敗画像")]
	[SerializeField] private Image m_WinnerResultImage;
	[SerializeField] private Sprite m_RedVictorySprite;
	[SerializeField] private Sprite m_BlueVictorySprite;
	[SerializeField] private Sprite m_DrawSprite;

	[Header("参加プレイヤー表示(3Dキャラクター台座)")]
	[Tooltip("リザルトシーン上に配置されたLobbyPlayerDisplayの配列(前半分Red・後半分Blue)")]
	[SerializeField] private LobbyPlayerDisplay[] m_PlayerDisplays;
	[Tooltip("プレイヤー外見カタログ参照(チームカラー適用用・任意)")]
	[SerializeField] private PlayerAppearanceCatalog m_AppearanceCatalog;

	[Header("ローカル個人表彰UI(任意)")]
	[Tooltip("ローカルプレイヤーの個人表彰全体を覆うパネル(背景を含む親オブジェクト)")]
	[SerializeField] private GameObject m_LocalAwardsRoot;
	[Tooltip("ローカルプレイヤーの個人表彰を表示するスロット配列(最大3個)")]
	[SerializeField] private ResultAwardItemUI[] m_LocalAwardItems;
	[Tooltip("個人表彰が存在しない場合(観戦時等)に表示する代替テキスト(任意)")]
	[SerializeField] private TextMeshProUGUI m_NoLocalAwardsText;

	[Header("タイトル・ロビー復帰")]
	[SerializeField] private Button m_ReturnToTitleButton;
	[SerializeField] private string m_TitleSceneName;
	[Tooltip("LobbySceneへの同期復帰を待つクライアント向け案内テキスト(任意)")]
	[SerializeField] private TextMeshProUGUI m_ClientWaitNoticeText;

	private bool m_IsTransitioning;

	private void Awake()
	{
		if (m_ReturnToTitleButton != null)
		{
			m_ReturnToTitleButton.onClick.AddListener(() =>
			{
				var network = NetworkManager.Singleton;
				if (network != null && network.IsListening && network.IsServer &&
					ShouldPreserveConnectionForReturn(GetTargetReturnSceneName()))
					MenuButtonSound.RunSharedClick(this, m_ReturnToTitleButton.transform, OnReturnToTitleClicked);
				else
					MenuButtonSound.RunAfterClick(this, m_ReturnToTitleButton, OnReturnToTitleClicked);
			});
		}
	}

	private void Start()
	{
		// カーソルと入力をUI操作向けに開放
		PlayerInputReceiver.SetAllPaused(false);
		PlayerInputReceiver.SetCursorLocked(false);

		ConfigureReturnControlForRole();
		DisplayResult();
	}

	/// <summary>
	/// セッションデータストアから試合結果とプレイヤー情報を取得して画面に反映します。
	/// </summary>
	private void DisplayResult()
	{
		int redScore = 0;
		int blueScore = 0;
		ETeamType winnerTeam = ETeamType.None;

		if (SessionPlayerDataStore.Instance != null && SessionPlayerDataStore.Instance.LatestMatchResult.m_HasResult)
		{
			var matchResult = SessionPlayerDataStore.Instance.LatestMatchResult;
			redScore = matchResult.m_RedScore;
			blueScore = matchResult.m_BlueScore;
			winnerTeam = matchResult.m_WinnerTeam;
		}
		else if (MatchManager.Instance != null)
		{
			redScore = MatchManager.Instance.RedScore;
			blueScore = MatchManager.Instance.BlueScore;
			winnerTeam = MatchManager.Instance.WinnerTeam;
		}

		// スコア表示
		if (m_RedScoreText != null)
		{
			m_RedScoreText.text = redScore.ToString();
		}

		if (m_BlueScoreText != null)
		{
			m_BlueScoreText.text = blueScore.ToString();
		}

		// 勝敗画像の表示
		if (m_WinnerResultImage != null)
		{
			Sprite resultSprite = winnerTeam switch
			{
				ETeamType.Red => m_RedVictorySprite,
				ETeamType.Blue => m_BlueVictorySprite,
				_ => m_DrawSprite,
			};

			if (resultSprite != null)
			{
				m_WinnerResultImage.sprite = resultSprite;
				m_WinnerResultImage.enabled = true;
			}
			else
			{
				m_WinnerResultImage.enabled = false;
			}
		}

		SessionPlayerDataStore store = SessionPlayerDataStore.Instance;

		// 参加プレイヤーの3Dモデル・名前表示
		DisplayPlayerModels(store);

		// ローカルプレイヤーの個人表彰表示
		DisplayLocalPlayerAwards(store);
	}

	private void DisplayPlayerModels(SessionPlayerDataStore store)
	{
		if (m_PlayerDisplays == null || m_PlayerDisplays.Length == 0)
		{
			return;
		}

		for (int i = 0; i < m_PlayerDisplays.Length; i++)
		{
			if (m_PlayerDisplays[i] != null)
			{
				m_PlayerDisplays[i].gameObject.SetActive(false);
			}
		}

		IReadOnlyDictionary<ulong, LobbyPlayerData> allPlayers = store != null
			? store.GetAllPlayerData()
			: null;
		if (allPlayers == null || allPlayers.Count == 0)
		{
			return;
		}

		var redPlayers = new List<LobbyPlayerData>();
		var bluePlayers = new List<LobbyPlayerData>();
		foreach (KeyValuePair<ulong, LobbyPlayerData> kvp in allPlayers)
		{
			LobbyPlayerData playerData = kvp.Value;
			if (playerData.Team == ETeamType.Red)
			{
				redPlayers.Add(playerData);
			}
			else if (playerData.Team == ETeamType.Blue)
			{
				bluePlayers.Add(playerData);
			}
		}

		int halfSlots = Mathf.Max(1, m_PlayerDisplays.Length / 2);
		AssignTeamDisplays(redPlayers, 0, halfSlots);
		AssignTeamDisplays(bluePlayers, halfSlots, m_PlayerDisplays.Length - halfSlots);
	}

	private void AssignTeamDisplays(IReadOnlyList<LobbyPlayerData> teamPlayers, int startSlot, int maxSlots)
	{
		if (m_PlayerDisplays == null || maxSlots <= 0)
		{
			return;
		}

		int assignCount = Mathf.Min(teamPlayers.Count, maxSlots);
		for (int i = 0; i < assignCount; i++)
		{
			int slotIndex = startSlot + i;
			if (slotIndex < 0 || slotIndex >= m_PlayerDisplays.Length)
			{
				break;
			}

			LobbyPlayerDisplay display = m_PlayerDisplays[slotIndex];
			if (display != null)
			{
				LobbyPlayerData playerData = teamPlayers[i];
				display.gameObject.SetActive(true);
				display.ApplyPlayerData(playerData, GetTeamColor(playerData.Team));
				display.ResetAnimationState();
			}
		}
	}

	private Color GetTeamColor(ETeamType team)
	{
		if (m_AppearanceCatalog != null)
		{
			return m_AppearanceCatalog.GetTeamDisplayColor(team);
		}

		return team switch
		{
			ETeamType.Red => new Color(1.0f, 0.4f, 0.4f),
			ETeamType.Blue => new Color(0.4f, 0.6f, 1.0f),
			_ => Color.white,
		};
	}

	private void DisplayLocalPlayerAwards(SessionPlayerDataStore store)
	{
		if (m_LocalAwardItems == null || m_LocalAwardItems.Length == 0)
		{
			if (m_LocalAwardsRoot != null)
			{
				m_LocalAwardsRoot.SetActive(false);
			}

			return;
		}

		ulong localClientId = (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
			? NetworkManager.Singleton.LocalClientId
			: 0;

		PlayerMatchSummary summary = null;
		bool hasAwards = store != null
			&& store.TryGetPlayerSummary(localClientId, out summary)
			&& summary.m_Awards != null
			&& summary.m_Awards.Length > 0;

		if (!hasAwards)
		{
			HideAllLocalAwardItems();
			bool showEmptyNotice = m_NoLocalAwardsText != null;
			if (m_LocalAwardsRoot != null)
			{
				m_LocalAwardsRoot.SetActive(showEmptyNotice);
			}

			if (m_NoLocalAwardsText != null)
			{
				m_NoLocalAwardsText.gameObject.SetActive(true);
			}

			return;
		}

		if (m_LocalAwardsRoot != null)
		{
			m_LocalAwardsRoot.SetActive(true);
		}

		if (m_NoLocalAwardsText != null)
		{
			m_NoLocalAwardsText.gameObject.SetActive(false);
		}

		PlayerAwardEntry[] awards = summary.m_Awards;
		for (int i = 0; i < m_LocalAwardItems.Length; i++)
		{
			ResultAwardItemUI item = m_LocalAwardItems[i];
			if (item == null)
			{
				continue;
			}

			if (i < awards.Length)
			{
				item.SetAward(awards[i]);
			}
			else
			{
				item.Hide();
			}
		}
	}

	private void HideAllLocalAwardItems()
	{
		if (m_LocalAwardItems == null)
		{
			return;
		}

		for (int i = 0; i < m_LocalAwardItems.Length; i++)
		{
			if (m_LocalAwardItems[i] != null)
			{
				m_LocalAwardItems[i].Hide();
			}
		}
	}

	private void ConfigureReturnControlForRole()
	{
		bool waitForHost = IsWaitingForHostLobbyTransition();

		if (m_ReturnToTitleButton != null)
		{
			bool showReturnButton = !waitForHost;
			m_ReturnToTitleButton.gameObject.SetActive(showReturnButton);

			if (showReturnButton)
			{
				if (!m_ReturnToTitleButton.TryGetComponent<UIFocusGlowOutline>(out _))
				{
					m_ReturnToTitleButton.gameObject.AddComponent<UIFocusGlowOutline>();
				}

				if (EventSystem.current != null &&
					m_ReturnToTitleButton.gameObject.activeInHierarchy &&
					m_ReturnToTitleButton.IsInteractable())
				{
					EventSystem.current.SetSelectedGameObject(null);
					EventSystem.current.SetSelectedGameObject(m_ReturnToTitleButton.gameObject);
				}
			}
		}

		if (m_ClientWaitNoticeText != null)
		{
			m_ClientWaitNoticeText.gameObject.SetActive(waitForHost);
		}
	}

	private string GetTargetReturnSceneName()
	{
		return !string.IsNullOrEmpty(m_TitleSceneName) ? m_TitleSceneName : "TitleScene";
	}

	private bool ShouldPreserveConnectionForReturn(string targetScene)
	{
		return !string.Equals(targetScene, "TitleScene", System.StringComparison.OrdinalIgnoreCase);
	}

	private bool IsWaitingForHostLobbyTransition()
	{
		if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening)
		{
			return false;
		}

		string targetScene = GetTargetReturnSceneName();
		return ShouldPreserveConnectionForReturn(targetScene) && !NetworkManager.Singleton.IsServer;
	}

	/// <summary>
	/// 遷移先設定および接続ロールに応じてロビーへ同期復帰、または切断してタイトル画面へ戻ります。
	/// </summary>
	private void OnReturnToTitleClicked()
	{
		if (m_IsTransitioning)
		{
			return;
		}

		string targetScene = GetTargetReturnSceneName();
		bool isConnected = NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening;

		if (isConnected && ShouldPreserveConnectionForReturn(targetScene))
		{
			// 接続維持でのLobbyScene復帰はホスト(サーバー)のみから全員一括で実行します。
			if (!NetworkManager.Singleton.IsServer)
			{
				return;
			}

			if (NetworkManager.Singleton.SceneManager == null)
			{
				Debug.LogWarning("[ResultUIController] NetworkSceneManagerが見つからないためロビー復帰を実行できません。");
				return;
			}

			m_IsTransitioning = true;
			SessionPlayerDataStore.Instance?.ResetAllReadyStates();
			PlayerInputReceiver.SetAllPaused(false);
			PlayerInputReceiver.SetCursorLocked(false);
			NetworkSceneTimeoutController.LoadNetworkScene(targetScene, LoadSceneMode.Single, status =>
			{
				if (this != null && status != SceneEventProgressStatus.Started) m_IsTransitioning = false;
			});
			return;
		}

		m_IsTransitioning = true;
		MatchManager.ResetDebugModeFlags();
		if (isConnected)
		{
			NetworkManager.Singleton.Shutdown();
		}

		SceneManager.LoadScene(targetScene);
		MenuButtonSound.NotifySceneExit();
	}
}
