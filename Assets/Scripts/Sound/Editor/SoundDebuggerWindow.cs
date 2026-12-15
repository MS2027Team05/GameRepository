using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace SoundSystem
{
	/// <summary>この端末の再生中の音を一覧にし、設定アセットとScene上の音源を直接選択できます。</summary>
	/// <remarks>履歴は直近64件を保持します。表示の更新はEditorのInspector更新に合わせます。</remarks>
	[InitializeOnLoad]
	internal sealed class SoundDebuggerWindow : EditorWindow
	{
		private static readonly Queue<string> m_History = new Queue<string>(64);
		private readonly List<AudioSource> m_Sources = new List<AudioSource>();
		private Vector2 m_Scroll;
		private string m_Search = string.Empty;
		private bool m_Details;
		private ulong? m_SelectedEar;
		private int m_Tab;
		private static readonly string[] m_Tabs = { "再生中", "再生履歴", "事前ロード", "ロード待ち" };
		private Vector2 m_HistoryScroll;
		private Vector2 m_PreloadScroll;
		private Vector2 m_PreloadStateScroll;
		private bool m_ShowPreloadStates;
		private Vector2 m_WaitScroll;
		private static readonly Queue<string> m_PreloadHistory = new Queue<string>(64);
		private static readonly Queue<string> m_WaitHistory = new Queue<string>(64);
		private readonly string[] m_LogBuffer = new string[64];
		private static readonly List<AudioClip> m_BgmClips = new List<AudioClip>(64);
		private static readonly Dictionary<AudioClip, double> m_BgmRequests = new Dictionary<AudioClip, double>();
		private static readonly Dictionary<AudioClip, double> m_BgmLoadMilliseconds = new Dictionary<AudioClip, double>();
		private static readonly HashSet<AudioClip> m_BgmLoadingObserved = new HashSet<AudioClip>();
		private static readonly List<AudioClip> m_BgmFinished = new List<AudioClip>();
		private bool m_SpatialOnly;

		static SoundDebuggerWindow()
		{
			SoundManager.PlaybackReported += Record;
			SoundManager.BgmDebugReported += RecordBgm;
			EditorApplication.update += PollBgmLoads;
			EditorApplication.playModeStateChanged += state =>
			{
				if (state == PlayModeStateChange.ExitingEditMode)
				{
					m_History.Clear();
					m_PreloadHistory.Clear();
					m_WaitHistory.Clear();
					m_BgmClips.Clear();
					m_BgmRequests.Clear();
					m_BgmLoadMilliseconds.Clear();
					m_BgmFinished.Clear();
					m_BgmLoadingObserved.Clear();
				}
			};
		}

		private static void Record(SoundData data, string message)
		{
			if (m_History.Count == 64)
			{
				m_History.Dequeue();
			}
			m_History.Enqueue($"{Time.realtimeSinceStartupAsDouble:F3} 秒  {data.name}  {message}");
		}

		private static void AppendHistory(Queue<string> history, AudioClip clip, string message, double timestamp)
		{
			if (history.Count >= 64) history.Dequeue();
			string clipName = clip != null ? clip.name : "-";
			history.Enqueue($"{timestamp:F3} 秒  {clipName}  {message}");
		}

		private static void RecordBgm(AudioClip clip, string message, double timestamp, SoundManager.EBgmDebugCategory category)
		{
			if (category == SoundManager.EBgmDebugCategory.Waiting)
			{
				AppendHistory(m_WaitHistory, clip, message, timestamp);
				return;
			}
			if (category == SoundManager.EBgmDebugCategory.Playback)
			{
				// 再生開始は既存のPlaybackReportedにも記録されるため重複させません。
				if (message != "再生開始") AppendHistory(m_History, clip, message, timestamp);
				return;
			}

			if (clip != null && !m_BgmClips.Contains(clip))
			{
				if (m_BgmClips.Count >= 64)
				{
					var oldest = m_BgmClips[0];
					m_BgmClips.RemoveAt(0);
					m_BgmRequests.Remove(oldest);
					m_BgmLoadingObserved.Remove(oldest);
					m_BgmLoadMilliseconds.Remove(oldest);
				}
				m_BgmClips.Add(clip);
			}

			if (clip != null)
			{
				if (message == "事前ロード要求")
				{
					m_BgmRequests[clip] = timestamp;
					m_BgmLoadingObserved.Remove(clip);
					m_BgmLoadMilliseconds.Remove(clip);
				}
				else if (message == "ロード失敗")
				{
					m_BgmRequests.Remove(clip);
					m_BgmLoadingObserved.Remove(clip);
				}
			}

			AppendHistory(m_PreloadHistory, clip, message, timestamp);
			if (message == "ロード受付") PollBgmLoads();
		}

		private static void PollBgmLoads()
		{
			if (!EditorApplication.isPlaying || m_BgmRequests.Count == 0) return;
			double now = Time.realtimeSinceStartupAsDouble;
			m_BgmFinished.Clear();
			foreach (var pair in m_BgmRequests)
			{
				AudioClip clip = pair.Key;
				if (clip == null)
				{
					m_BgmFinished.Add(clip);
					continue;
				}
				var state = clip.loadState;
				if (state == AudioDataLoadState.Loaded)
				{
					double elapsed = System.Math.Max(0d, (now - pair.Value) * 1000d);
					m_BgmLoadMilliseconds[clip] = elapsed;
					AppendHistory(m_PreloadHistory, clip, $"ロード完了を確認 {elapsed:F2} ms", now);
					m_BgmFinished.Add(clip);
				}
				else if (state == AudioDataLoadState.Loading && m_BgmLoadingObserved.Add(clip))
				{
					AppendHistory(m_PreloadHistory, clip, "ロード中を確認", now);
				}
				else if (state == AudioDataLoadState.Failed)
				{
					AppendHistory(m_PreloadHistory, clip, "ロード失敗を確認", now);
					m_BgmFinished.Add(clip);
				}
			}
			foreach (AudioClip clip in m_BgmFinished)
			{
				m_BgmRequests.Remove(clip);
				m_BgmLoadingObserved.Remove(clip);
			}
		}

		private void DrawLatestHistory(Queue<string> history, ref Vector2 scroll)
		{
			using (new EditorGUILayout.HorizontalScope())
			{
				EditorGUILayout.LabelField($"最新順 / {history.Count} 件 / 端末の実時間(秒)");
				if (GUILayout.Button("先頭へ", GUILayout.Width(70f))) scroll = Vector2.zero;
				if (GUILayout.Button("履歴クリア", GUILayout.Width(90f)))
				{
					history.Clear();
					scroll = Vector2.zero;
				}
			}

			scroll = EditorGUILayout.BeginScrollView(scroll);
			int count = history.Count;
			history.CopyTo(m_LogBuffer, 0);
			for (int i = count - 1; i >= 0; i--)
				EditorGUILayout.LabelField(m_LogBuffer[i], EditorStyles.wordWrappedLabel);
			EditorGUILayout.EndScrollView();
		}

		private void DrawPreload()
		{
			m_ShowPreloadStates = EditorGUILayout.Foldout(m_ShowPreloadStates, $"事前ロード状態 ({m_BgmClips.Count} 音源)", true);
			if (m_ShowPreloadStates)
			{
				EditorGUILayout.LabelField("LoadedはStreaming素材全体の展開完了を意味しません。", EditorStyles.wordWrappedLabel);
				m_PreloadStateScroll = EditorGUILayout.BeginScrollView(m_PreloadStateScroll, GUILayout.MaxHeight(140f));
				for (int i = m_BgmClips.Count - 1; i >= 0; i--)
				{
					AudioClip clip = m_BgmClips[i];
					if (clip == null) continue;
					string elapsed = m_BgmLoadMilliseconds.TryGetValue(clip, out double ms) ? $"{ms:F2} ms" : "-";
					EditorGUILayout.LabelField(clip.name, $"{clip.loadState} / {clip.loadType} / {elapsed}");
				}
				EditorGUILayout.EndScrollView();
			}
			DrawLatestHistory(m_PreloadHistory, ref m_PreloadScroll);
		}

		[MenuItem("Tools/Sound/Sound Debugger")]
		private static void Open() => GetWindow<SoundDebuggerWindow>("Sound Debugger");

		private static void DrawGain(string label, float value, System.Action<float> apply)
		{
			EditorGUI.BeginChangeCheck();
			float gain = EditorGUILayout.Slider(label, value, 0f, 1f);
			if (EditorGUI.EndChangeCheck())
			{
				apply(gain);
			}
		}

		private void OnInspectorUpdate() => Repaint();

		private void OnGUI()
		{
			int tab = GUILayout.Toolbar(m_Tab, m_Tabs);
			if (tab != m_Tab)
			{
				m_Tab = tab;
				m_HistoryScroll = Vector2.zero;
				m_PreloadScroll = Vector2.zero;
				m_WaitScroll = Vector2.zero;
			}

			switch (m_Tab)
			{
				case 1:
					DrawLatestHistory(m_History, ref m_HistoryScroll);
					return;
				case 2:
					DrawPreload();
					return;
				case 3:
					DrawLatestHistory(m_WaitHistory, ref m_WaitScroll);
					return;
			}
			SoundGizmoDrawer.DrawControls();
			var manager = SoundManager.Instance;
			if (manager == null)
			{
				EditorGUILayout.HelpBox("GameSceneでSoundManagerが起動すると、この端末の再生状態を表示します。", MessageType.Info);
				return;
			}
			var network = Unity.Netcode.NetworkManager.Singleton;
			var match = MatchManager.Instance;
			if (network != null && network.IsServer && match != null && match.IsSpawned)
			{
				using (new EditorGUILayout.HorizontalScope())
				{
					if (GUILayout.Toggle(!m_SelectedEar.HasValue, "ローカル詳細", EditorStyles.miniButton)) m_SelectedEar = null;
					foreach (ulong id in network.ConnectedClientsIds)
					{
						string label = $"Player {id}";
						var profiles = SessionPlayerDataStore.Instance;
						if (profiles != null && profiles.GetAllPlayerData().TryGetValue(id, out var player))
						{
							label = $"{player.PlayerName} ({id})";
						}
						if (GUILayout.Toggle(m_SelectedEar == id, label, EditorStyles.miniButton)) m_SelectedEar = id;
					}
				}
				if (m_SelectedEar.HasValue && network.ConnectedClients.ContainsKey(m_SelectedEar.Value))
				{
					EditorGUILayout.HelpBox(match.InspectPlayerAudio(m_SelectedEar.Value), MessageType.Info);
					EditorGUILayout.LabelField("音量は各端末の再生状態と距離からの推定です。");
					return;
				}
				m_SelectedEar = null;
			}
			DrawGain("全体音量", SoundMixerController.Master, SoundMixerController.SetMaster);
			DrawGain("BGM音量", SoundMixerController.Bgm, SoundMixerController.SetBgm);
			DrawGain("SE音量", SoundMixerController.Se, SoundMixerController.SetSe);
			m_Search = EditorGUILayout.TextField("音名・クリップ検索", m_Search);
			m_Details = EditorGUILayout.Toggle("詳細表示", m_Details);
			m_SpatialOnly = EditorGUILayout.Toggle("3D音のみ", m_SpatialOnly);
			manager.GetComponentsInChildren<AudioSource>(m_Sources);
			int active = 0;
			foreach (AudioSource source in m_Sources)
			{
				if (source.clip != null)
				{
					active++;
				}
			}
			var listeners = FindObjectsByType<AudioListener>(FindObjectsSortMode.None);
			int count = 0;
			AudioListener listener = null;
			foreach (var item in listeners)
			{
				if (item.isActiveAndEnabled)
				{
					count++;
					listener = item;
				}
			}
			EditorGUILayout.LabelField($"使用中 {active} / 確保済み {m_Sources.Count}   有効なListener {count}");
			if (count != 1)
			{
				EditorGUILayout.HelpBox("この端末で有効なListenerの数を確認してください。", MessageType.Warning);
			}
			m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
			foreach (var source in m_Sources)
			{
				if (source.clip == null || (m_SpatialOnly && source.spatialBlend <= 0f) ||
					!manager.TryInspect(source, out var data, out var target, out var handle))
				{
					continue;
				}
				if (!(data.name + " " + source.clip.name).Contains(m_Search, System.StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
				{
					EditorGUILayout.LabelField(data.name, $"{(source.isPlaying ? "再生中" : "停止中")} / {(source.loop ? "ループ" : "単発")} / 素材 ×{manager.GetClipGain(handle):F2} / AudioSource {source.volume:F2}");
					if (m_Details)
					{
						EditorGUILayout.LabelField($"Clip {source.clip.name}   {source.time:F2} 秒   Pitch {source.pitch:F2}   優先度 {source.priority}");
						EditorGUILayout.LabelField($"座標 {source.transform.position}   減衰 {source.rolloffMode}   距離範囲 {source.minDistance:F1} ～ {source.maxDistance:F1}");
						EditorGUILayout.LabelField($"出力 {source.outputAudioMixerGroup?.name ?? "標準"}   追従 {target?.name ?? "なし"}   仮想化 {source.isVirtual}");
						if (source.TryGetComponent(out OcclusionProcessor occlusion) && source.spatialBlend > 0f)
						{
							EditorGUILayout.LabelField("遮蔽判定", occlusion.IsBlocked ? "壁あり" : "遮蔽なし");
						}
						if (count == 1 && source.spatialBlend > 0f)
						{
							EditorGUILayout.LabelField($"Listenerまで {Vector3.Distance(source.transform.position, listener.transform.position):F1} m");
						}
					}
					using (new EditorGUILayout.HorizontalScope())
					{
						if (GUILayout.Button("設定を編集"))
						{
							Selection.activeObject = data;
						}
						if (GUILayout.Button("Sceneで選択"))
						{
							Selection.activeGameObject = source.gameObject;
							SceneView.lastActiveSceneView?.FrameSelected();
						}
						if (GUILayout.Button("停止"))
						{
							manager.Stop(handle);
						}
					}
				}
			}
			EditorGUILayout.EndScrollView();
		}
	}
}
