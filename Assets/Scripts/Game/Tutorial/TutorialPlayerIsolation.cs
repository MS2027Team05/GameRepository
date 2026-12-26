using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// チュートリアル中もネットワーク上のPlayerObjectを維持し、各端末で描画・音・衝突だけを分離します。
/// </summary>
internal sealed class TutorialPlayerIsolation
{
	private sealed class Entry
	{
		public PlayerController Player { get; }
		public Collider[] Colliders { get; }
		public bool IsHidden { get; private set; }

		private readonly Dictionary<Renderer, bool> m_RendererStates = new Dictionary<Renderer, bool>();
		private readonly Dictionary<Canvas, bool> m_CanvasStates = new Dictionary<Canvas, bool>();
		private readonly Dictionary<Light, bool> m_LightStates = new Dictionary<Light, bool>();
		private readonly Dictionary<AudioSource, bool> m_AudioStates = new Dictionary<AudioSource, bool>();
		private readonly Dictionary<Collider, bool> m_ColliderStates = new Dictionary<Collider, bool>();
		private readonly List<Renderer> m_Renderers = new List<Renderer>();
		private readonly List<Canvas> m_Canvases = new List<Canvas>();
		private readonly List<Light> m_Lights = new List<Light>();
		private readonly List<AudioSource> m_AudioSources = new List<AudioSource>();

		public Entry(PlayerController player)
		{
			Player = player;
			Colliders = player.GetComponentsInChildren<Collider>(true);
		}

		public bool RefreshHidden(bool hidden, bool disableProxyColliders)
		{
			if (Player == null) return false;
			if (!hidden)
			{
				if (IsHidden) Restore();
				return false;
			}

			bool newlyHidden = !IsHidden;
			if (newlyHidden)
			{
				IsHidden = true;
				Player.SetTutorialPresentationHidden(true);
			}

			// 回復電撃など実行中に生成されるRendererも隠します。Listは再利用し、元の状態を一度だけ保存します。
			m_Renderers.Clear();
			Player.GetComponentsInChildren<Renderer>(true, m_Renderers);
			foreach (Renderer renderer in m_Renderers)
			{
				if (renderer == null) continue;
				if (!m_RendererStates.ContainsKey(renderer)) m_RendererStates.Add(renderer, renderer.forceRenderingOff);
				renderer.forceRenderingOff = true;
			}

			m_Canvases.Clear();
			Player.GetComponentsInChildren<Canvas>(true, m_Canvases);
			foreach (Canvas canvas in m_Canvases)
			{
				if (canvas == null) continue;
				if (!m_CanvasStates.ContainsKey(canvas)) m_CanvasStates.Add(canvas, canvas.enabled);
				canvas.enabled = false;
			}

			m_Lights.Clear();
			Player.GetComponentsInChildren<Light>(true, m_Lights);
			foreach (Light light in m_Lights)
			{
				if (light == null) continue;
				if (!m_LightStates.ContainsKey(light)) m_LightStates.Add(light, light.enabled);
				light.enabled = false;
			}

			m_AudioSources.Clear();
			Player.GetComponentsInChildren<AudioSource>(true, m_AudioSources);
			foreach (AudioSource source in m_AudioSources)
			{
				if (source == null) continue;
				if (!m_AudioStates.ContainsKey(source)) m_AudioStates.Add(source, source.mute);
				source.mute = true;
			}

			// Client側の非Ownerコピーに限りColliderを停止します。
			// Host/Serverの実体は各人のボールや権限処理に必要なため残します。
			if (disableProxyColliders) SuppressProxyColliders();
			return newlyHidden;
		}

		public void SuppressProxyColliders()
		{
			foreach (Collider collider in Colliders)
			{
				if (collider == null) continue;
				if (!m_ColliderStates.ContainsKey(collider)) m_ColliderStates.Add(collider, collider.enabled);
				collider.enabled = false;
			}
		}

		public void Restore()
		{
			foreach (var pair in m_RendererStates)
			{
				if (pair.Key != null) pair.Key.forceRenderingOff = pair.Value;
			}
			foreach (var pair in m_CanvasStates)
			{
				if (pair.Key != null) pair.Key.enabled = pair.Value;
			}
			foreach (var pair in m_LightStates)
			{
				if (pair.Key != null) pair.Key.enabled = pair.Value;
			}
			foreach (var pair in m_AudioStates)
			{
				if (pair.Key != null) pair.Key.mute = pair.Value;
			}
			foreach (var pair in m_ColliderStates)
			{
				if (pair.Key != null) pair.Key.enabled = pair.Value;
			}
			m_RendererStates.Clear();
			m_CanvasStates.Clear();
			m_LightStates.Clear();
			m_AudioStates.Clear();
			m_ColliderStates.Clear();
			m_Renderers.Clear();
			m_Canvases.Clear();
			m_Lights.Clear();
			m_AudioSources.Clear();
			IsHidden = false;
			if (Player != null) Player.SetTutorialPresentationHidden(false);
		}
	}

	private readonly Dictionary<ulong, Entry> m_Players = new Dictionary<ulong, Entry>();
	private readonly Dictionary<Collider, ulong> m_ColliderOwners = new Dictionary<Collider, ulong>();
	private readonly Dictionary<(Collider First, Collider Second), bool> m_OriginalIgnore = new Dictionary<(Collider, Collider), bool>();

	public void Activate(MatchManager match)
	{
		foreach (PlayerController player in Object.FindObjectsByType<PlayerController>(
			FindObjectsInactive.Include, FindObjectsSortMode.None))
		{
			Register(player);
		}
		RefreshPresentation(match);
		RefreshCollisions(match);
	}

	public void Register(PlayerController player)
	{
		if (player == null || !player.IsSpawned) return;
		ulong clientId = player.OwnerClientId;
		if (m_Players.TryGetValue(clientId, out Entry current))
		{
			if (current.Player == player) return;
			Remove(clientId);
		}

		Entry entry = new Entry(player);
		m_Players.Add(clientId, entry);
		foreach (Collider collider in entry.Colliders)
		{
			if (collider != null) m_ColliderOwners[collider] = clientId;
		}
	}

	public void RefreshPresentation(MatchManager match)
	{
		bool visibilityChanged = false;
		foreach (var pair in m_Players)
		{
			bool wasHidden = pair.Value.IsHidden;
			bool hidden = match.ShouldHideTutorialPlayer(pair.Key);
			if (pair.Value.RefreshHidden(hidden, !match.IsServer))
			{
				GameSoundBank.StopRemoteTutorialPlayerSounds(pair.Key);
			}
			if (wasHidden != pair.Value.IsHidden) visibilityChanged = true;
		}
		if (visibilityChanged) PlayerNamePlate.RefreshAll();
	}

	/// <summary>
	/// 通常の物理衝突にはペア単位のIgnoreCollisionを適用します。
	/// Ownerと他人の間だけでなく、Serverに存在する全プレイヤー間を対象とします。
	/// </summary>
	public void RefreshCollisions(MatchManager match)
	{
		if (!match.IsServer)
		{
			foreach (var pair in m_Players)
			{
				if (match.ShouldHideTutorialPlayer(pair.Key)) pair.Value.SuppressProxyColliders();
			}
			return;
		}

		foreach (var left in m_Players)
		{
			foreach (var right in m_Players)
			{
				if (right.Key <= left.Key) continue;
				bool separate = match.ShouldSeparateTutorialPlayers(left.Key, right.Key);
				foreach (Collider a in left.Value.Colliders)
				{
					if (!IsActive(a)) continue;
					foreach (Collider b in right.Value.Colliders)
					{
						if (!IsActive(b)) continue;
						var key = (a, b);
						if (separate)
						{
							bool ignored = Physics.GetIgnoreCollision(a, b);
							if (!m_OriginalIgnore.ContainsKey(key)) m_OriginalIgnore.Add(key, ignored);
							if (!ignored) Physics.IgnoreCollision(a, b, true);
						}
						else if (m_OriginalIgnore.TryGetValue(key, out bool original))
						{
							Physics.IgnoreCollision(a, b, original);
							m_OriginalIgnore.Remove(key);
						}
					}
				}
			}
		}
	}

	private static bool IsActive(Collider collider) =>
		collider != null && collider.enabled && collider.gameObject.activeInHierarchy;

	public bool IsHiddenCollider(MatchManager match, Collider collider) =>
		collider != null && m_ColliderOwners.TryGetValue(collider, out ulong clientId) &&
		match.ShouldHideTutorialPlayer(clientId);

	public void Remove(ulong clientId)
	{
		if (!m_Players.TryGetValue(clientId, out Entry entry)) return;
		RestoreCollisionPairs();
		entry.Restore();
		foreach (Collider collider in entry.Colliders)
		{
			if (!ReferenceEquals(collider, null)) m_ColliderOwners.Remove(collider);
		}
		m_Players.Remove(clientId);
	}

	private void RestoreCollisionPairs()
	{
		foreach (var pair in m_OriginalIgnore)
		{
			Collider a = pair.Key.First;
			Collider b = pair.Key.Second;
			if (IsActive(a) && IsActive(b)) Physics.IgnoreCollision(a, b, pair.Value);
		}
		m_OriginalIgnore.Clear();
	}

	public void Clear()
	{
		RestoreCollisionPairs();
		foreach (Entry entry in m_Players.Values) entry.Restore();
		m_Players.Clear();
		m_ColliderOwners.Clear();
	}
}
