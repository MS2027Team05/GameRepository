using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// 観戦端末上で受信した実況イベントを調停し、テンプレートからランダム選出・文言整形を行って
/// 字幕UIへ表示を指示するコントローラー。
/// </summary>
public sealed class SpectatorCommentaryController : MonoBehaviour
{
	private const string m_DefaultCatalogResourcePath = "Spectator/SpectatorCommentaryCatalog";
	private const string m_DefaultRedTeamLabel = "赤チーム";
	private const string m_DefaultBlueTeamLabel = "青チーム";
	private const string m_DefaultRedTeamColorHex = "#FF5555";
	private const string m_DefaultBlueTeamColorHex = "#5588FF";
	private const float m_DefaultDisplayDuration = 3.5f;

	[Header("実況文言カタログ")]
	[Tooltip("未設定時はResources/Spectator/SpectatorCommentaryCatalogから自動読込します。")]
	[SerializeField] private SpectatorCommentaryCatalog m_Catalog;

	[Header("表示先UIコントローラー(未設定時は自動検索)")]
	[SerializeField] private SpectatorCommentaryUIController m_UIController;

	/// <summary>
	/// 整形済みの実況テキストが確定した際に通知します(テキスト, 表示時間秒)。
	/// </summary>
	public event Action<string, float> OnCommentaryGenerated;

	private readonly Dictionary<ECommentaryEventType, float> m_LastPlayedTimeByEvent = new Dictionary<ECommentaryEventType, float>(24);
	private readonly Dictionary<ECommentaryEventType, int> m_LastTemplateIndexByEvent = new Dictionary<ECommentaryEventType, int>(24);
	private readonly Dictionary<ECommentaryEventType, SpectatorCommentaryCatalog.CommentaryTemplateEntry> m_FallbackLookup =
		new Dictionary<ECommentaryEventType, SpectatorCommentaryCatalog.CommentaryTemplateEntry>(24);
	private readonly StringBuilder m_FormatBuilder = new StringBuilder(256);

	private MatchManager m_SubscribedMatchManager;
	private int m_CurrentPriority;
	private float m_CurrentDisplayEndTime;
	private bool m_IsFallbackInitialized;

	private void Awake()
	{
		if (m_Catalog == null)
		{
			m_Catalog = Resources.Load<SpectatorCommentaryCatalog>(m_DefaultCatalogResourcePath);
		}

		if (m_UIController == null)
		{
			m_UIController = FindFirstObjectByType<SpectatorCommentaryUIController>(FindObjectsInactive.Include);
		}
	}

	private void OnEnable()
	{
		TrySubscribeMatchManager();
	}

	private void OnDisable()
	{
		UnsubscribeMatchManager();
	}

	private void Update()
	{
		if (m_SubscribedMatchManager == null)
		{
			TrySubscribeMatchManager();
		}
	}

	private void TrySubscribeMatchManager()
	{
		if (m_SubscribedMatchManager == null && MatchManager.Instance != null)
		{
			m_SubscribedMatchManager = MatchManager.Instance;
			m_SubscribedMatchManager.SpectatorCommentaryReceived += HandleCommentaryReceived;
		}
	}

	private void UnsubscribeMatchManager()
	{
		if (m_SubscribedMatchManager == null)
		{
			return;
		}

		m_SubscribedMatchManager.SpectatorCommentaryReceived -= HandleCommentaryReceived;
		m_SubscribedMatchManager = null;
	}

	private void HandleCommentaryReceived(SpectatorCommentaryMessage message)
	{
		// 観戦映像を出力していない純粋プレイヤー端末では字幕処理を行わない
		if (SpectatorDisplayManager.ActiveSpectatorCamera == null && !SpectatorDisplayManager.IsLocalSpectator)
		{
			return;
		}

		if (message.m_EventType == ECommentaryEventType.None)
		{
			return;
		}

		if (!TryResolveTemplateEntry(message.m_EventType, out SpectatorCommentaryCatalog.CommentaryTemplateEntry entry))
		{
			return;
		}

		float now = Time.unscaledTime;
		if (entry.m_CooldownSeconds > 0f &&
			m_LastPlayedTimeByEvent.TryGetValue(message.m_EventType, out float lastPlayedTime) &&
			now - lastPlayedTime < entry.m_CooldownSeconds)
		{
			return;
		}

		// 現在表示中の字幕がある間は、より優先度が低いイベントを抑制
		if (now < m_CurrentDisplayEndTime && entry.m_Priority < m_CurrentPriority)
		{
			return;
		}

		string template = SelectTemplateWithoutRepeat(message.m_EventType, entry.m_Templates, message.m_VariantSeed);
		if (string.IsNullOrEmpty(template))
		{
			return;
		}

		string formatted = FormatTemplate(template, in message);
		float displayDuration = entry.m_DisplayDuration > 0.1f ? entry.m_DisplayDuration : m_DefaultDisplayDuration;

		m_LastPlayedTimeByEvent[message.m_EventType] = now;
		m_CurrentPriority = entry.m_Priority;
		// タイプライター時間を含めた概算の占有時間を記録
		m_CurrentDisplayEndTime = now + displayDuration + 0.8f;

		if (m_UIController == null)
		{
			m_UIController = FindFirstObjectByType<SpectatorCommentaryUIController>(FindObjectsInactive.Include);
		}

		m_UIController?.ShowCommentary(formatted, displayDuration);
		OnCommentaryGenerated?.Invoke(formatted, displayDuration);
	}

	private bool TryResolveTemplateEntry(
		ECommentaryEventType eventType,
		out SpectatorCommentaryCatalog.CommentaryTemplateEntry entry)
	{
		if (m_Catalog != null && m_Catalog.TryGetEntry(eventType, out entry))
		{
			return true;
		}

		EnsureFallbackEntries();
		return m_FallbackLookup.TryGetValue(eventType, out entry) &&
			entry != null &&
			entry.m_Templates != null &&
			entry.m_Templates.Length > 0;
	}

	private void EnsureFallbackEntries()
	{
		if (m_IsFallbackInitialized)
		{
			return;
		}

		m_IsFallbackInitialized = true;
		SpectatorCommentaryCatalog.CommentaryTemplateEntry[] defaults = SpectatorCommentaryCatalog.CreateDefaultSportEntries();
		for (int i = 0; i < defaults.Length; i++)
		{
			SpectatorCommentaryCatalog.CommentaryTemplateEntry entry = defaults[i];
			if (entry != null && entry.m_EventType != ECommentaryEventType.None)
			{
				m_FallbackLookup[entry.m_EventType] = entry;
			}
		}
	}

	private string SelectTemplateWithoutRepeat(ECommentaryEventType eventType, string[] templates, ushort seed)
	{
		if (templates == null || templates.Length == 0)
		{
			return string.Empty;
		}

		int index = seed % templates.Length;
		if (templates.Length >= 2 &&
			m_LastTemplateIndexByEvent.TryGetValue(eventType, out int lastIndex) &&
			index == lastIndex)
		{
			index = (index + 1) % templates.Length;
		}

		m_LastTemplateIndexByEvent[eventType] = index;
		return templates[index];
	}

	private string FormatTemplate(string template, in SpectatorCommentaryMessage message)
	{
		m_FormatBuilder.Clear();
		m_FormatBuilder.Append(template);

		ETeamType mainTeam = message.m_Team == ETeamType.Blue ? ETeamType.Blue : ETeamType.Red;
		ETeamType opponentTeam = mainTeam == ETeamType.Red ? ETeamType.Blue : ETeamType.Red;

		ReplaceToken("{team}", FormatTeamName(mainTeam));
		ReplaceToken("{opponent}", FormatTeamName(opponentTeam));
		ReplaceToken("{scoreRed}", message.m_RedScore);
		ReplaceToken("{scoreBlue}", message.m_BlueScore);
		ReplaceToken("{primaryValue}", message.m_PrimaryValue);
		ReplaceToken("{passCount}", message.m_PrimaryValue);
		ReplaceToken("{distance}", message.m_PrimaryValue);
		ReplaceToken("{remainingSeconds}", message.m_PrimaryValue);

		return m_FormatBuilder.ToString();
	}

	private void ReplaceToken(string token, string replacement)
	{
		// プレースホルダーが含まれていない場合は不要なスキャン・変換を行わない
		for (int i = 0; i <= m_FormatBuilder.Length - token.Length; i++)
		{
			bool match = true;
			for (int j = 0; j < token.Length; j++)
			{
				if (m_FormatBuilder[i + j] != token[j])
				{
					match = false;
					break;
				}
			}

			if (match)
			{
				m_FormatBuilder.Replace(token, replacement);
				return;
			}
		}
	}

	private void ReplaceToken(string token, int value)
	{
		for (int i = 0; i <= m_FormatBuilder.Length - token.Length; i++)
		{
			bool match = true;
			for (int j = 0; j < token.Length; j++)
			{
				if (m_FormatBuilder[i + j] != token[j])
				{
					match = false;
					break;
				}
			}

			if (match)
			{
				m_FormatBuilder.Replace(token, value.ToString());
				return;
			}
		}
	}

	private string FormatTeamName(ETeamType team)
	{
		bool useColor = m_Catalog == null || m_Catalog.UseTeamColorTags;
		string label;
		string colorHex;

		if (team == ETeamType.Blue)
		{
			label = m_Catalog != null ? m_Catalog.BlueTeamLabel : m_DefaultBlueTeamLabel;
			colorHex = m_Catalog != null ? m_Catalog.BlueTeamColorHex : m_DefaultBlueTeamColorHex;
		}
		else
		{
			label = m_Catalog != null ? m_Catalog.RedTeamLabel : m_DefaultRedTeamLabel;
			colorHex = m_Catalog != null ? m_Catalog.RedTeamColorHex : m_DefaultRedTeamColorHex;
		}

		if (!useColor)
		{
			return label;
		}

		return $"<color={colorHex}>{label}</color>";
	}
}
