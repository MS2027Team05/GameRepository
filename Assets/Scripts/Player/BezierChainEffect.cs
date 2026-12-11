using UnityEngine;
using UnityEngine.VFX;
using UnityEngine.VFX.Utility;

/// <summary>
/// 元の4制御点の形状比率を保ち、プレイヤーと対象位置の間へ電撃を配置します。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(100)]
public sealed class BezierChainEffect : MonoBehaviour
{
	[SerializeField] private Transform m_StartPoint;
	[SerializeField] private Transform m_ControlPoint2;
	[SerializeField] private Transform m_ControlPoint3;
	[SerializeField] private Transform m_EndPoint;
	[Tooltip("始点の追従位置です。未設定の場合は呼び出し元のプレイヤー位置を使用します。")]
	[SerializeField] private Transform m_StartAnchor;

	private static readonly int m_BoundsCenterId = Shader.PropertyToID("ChainBoundsCenter");
	private static readonly int m_BoundsSizeId = Shader.PropertyToID("ChainBoundsSize");

	private VisualEffect[] m_Effects;
	private VFXPropertyBinder[] m_Binders;
	private VisualEffect[] m_BoundEffects;
	private Renderer[] m_Renderers;
	private Vector3[] m_BoundsPadding;
	private Vector3 m_ReferenceEnd;
	private Vector3 m_ReferenceControl2;
	private Vector3 m_ReferenceControl3;
	private Transform m_Player;
	private Vector3 m_Target;
	private bool m_IsInitialized;
	private bool m_IsConfigured;
	private bool m_IsPlaying;
	private PlayerAppearance m_ColorOwner;
	private LightningPrefabColor m_PrefabColor;

	private void Awake() => Initialize();

	private void OnEnable()
	{
		Initialize();
		if (m_ColorOwner != null) m_ColorOwner.EffectColorChanged += RefreshOwnerColor;
		RefreshOwnerColor();
	}

	/// <summary>同期済みの外見設定から色番号を受け取り、Graph内の既存パレットを選択します。</summary>
	private void RefreshOwnerColor()
	{
		if (m_PrefabColor == null) return;
		if (m_ColorOwner != null && m_ColorOwner.TryGetEffectColor(out Color color, out EHighlightColor? paletteColor))
		{
			m_PrefabColor.SetColor(color, paletteColor);
		}
		else
		{
			m_PrefabColor.RestoreColor();
		}
	}

	private void Initialize()
	{
		if (m_IsInitialized) return;
		m_IsInitialized = true;
		m_ColorOwner = GetComponentInParent<PlayerAppearance>();
		m_PrefabColor = new LightningPrefabColor(gameObject);
		m_Effects = GetComponentsInChildren<VisualEffect>(true);
		m_Binders = GetComponentsInChildren<VFXPropertyBinder>(true);
		m_BoundEffects = new VisualEffect[m_Binders.Length];
		for (int index = 0; index < m_Binders.Length; index++)
			m_BoundEffects[index] = m_Binders[index].GetComponent<VisualEffect>();
		m_Renderers = new Renderer[m_Effects.Length];
		m_BoundsPadding = new Vector3[m_Effects.Length];
		for (int index = 0; index < m_Effects.Length; index++)
		{
			VisualEffect effect = m_Effects[index];
			Renderer effectRenderer = effect.GetComponent<Renderer>();
			m_Renderers[index] = effectRenderer;
			if (effect.HasVector3(m_BoundsCenterId) && effect.HasVector3(m_BoundsSizeId))
			{
				// Graphに保存された初期範囲を、ノイズと粒子の大きさに対する余白として保持します。
				m_BoundsPadding[index] = effect.GetVector3(m_BoundsSizeId);
			}
			else
			{
				Debug.LogWarning("電撃VFX GraphにChainBoundsCenterとChainBoundsSizeを設定してください。", effect);
			}
			if (effectRenderer != null)
			{
				effectRenderer.enabled = false;
			}
			m_Effects[index].enabled = false;
		}
		if (m_StartPoint == null || m_ControlPoint2 == null || m_ControlPoint3 == null || m_EndPoint == null)
		{
			Debug.LogWarning("電撃のPos1～Pos4をBezierChainEffectへ設定してください。", this);
			return;
		}
		Vector3 origin = transform.InverseTransformPoint(m_StartPoint.position);
		m_ReferenceEnd = transform.InverseTransformPoint(m_EndPoint.position) - origin;
		m_ReferenceControl2 = transform.InverseTransformPoint(m_ControlPoint2.position) - origin;
		m_ReferenceControl3 = transform.InverseTransformPoint(m_ControlPoint3.position) - origin;
		m_IsConfigured = m_ReferenceEnd.sqrMagnitude > 0.000001f;
		if (!m_IsConfigured) Debug.LogWarning("電撃の初期始点と終点には異なる位置を設定してください。", this);
	}

	/// <summary>初回に取得した形状を使って位置を更新し、必要な場合だけ再生を開始します。</summary>
	public void Show(Transform player, Vector3 target)
	{
		Initialize();
		if (!m_IsConfigured || !isActiveAndEnabled || player == null) return;
		m_Player = player;
		m_Target = target;
		if (!UpdatePoints()) return;
		if (m_IsPlaying) return;
		m_IsPlaying = true;
		for (int index = 0; index < m_Effects.Length; index++)
		{
			if (m_Effects[index] == null) continue;
			m_Effects[index].enabled = true;
			m_Effects[index].Reinit();
			if (m_Renderers[index] != null) m_Renderers[index].enabled = true;
		}
		UpdateBounds();
	}

	/// <summary>粒子を初期化して非表示にし、次のアクションでも同じインスタンスを使用します。</summary>
	public void Hide()
	{
		m_Player = null;
		m_IsPlaying = false;
		if (!m_IsInitialized) return;
		for (int index = 0; index < m_Effects.Length; index++)
		{
			VisualEffect effect = m_Effects[index];
			if (m_Renderers[index] != null) m_Renderers[index].enabled = false;
			if (effect == null || !effect.enabled) continue;
			effect.Reinit();
			effect.Stop();
			effect.enabled = false;
		}
	}

	private void OnDisable()
	{
		if (m_ColorOwner != null) m_ColorOwner.EffectColorChanged -= RefreshOwnerColor;
		m_PrefabColor?.RestoreColor();
		Hide();
	}

	private void LateUpdate()
	{
		if (!m_IsPlaying) return;
		if (m_Player == null)
		{
			Hide();
			return;
		}
		UpdatePoints();
	}

	private bool UpdatePoints()
	{
		Vector3 start = m_StartAnchor != null ? m_StartAnchor.position : m_Player.position;
		Vector3 direction = m_Target - start;
		Vector3 reference = transform.TransformVector(m_ReferenceEnd);
		if (reference.sqrMagnitude <= 0.000001f)
		{
			Hide();
			return false;
		}
		float scale = direction.magnitude / reference.magnitude;
		Quaternion rotation = direction.sqrMagnitude > 0.000001f
			? Quaternion.FromToRotation(reference, direction) : Quaternion.identity;
		m_StartPoint.position = start;
		m_ControlPoint2.position = start + rotation * transform.TransformVector(m_ReferenceControl2) * scale;
		m_ControlPoint3.position = start + rotation * transform.TransformVector(m_ReferenceControl3) * scale;
		m_EndPoint.position = m_Target;

		// 通常のBinder更新より後にボールの描画位置が決まる場合も、同じフレームで反映します。
		for (int index = 0; index < m_Binders.Length; index++)
		{
			VFXPropertyBinder binder = m_Binders[index];
			if (binder == null || !binder.isActiveAndEnabled) continue;
			VisualEffect effect = m_BoundEffects[index];
			if (effect == null) continue;
			foreach (VFXBinderBase binding in binder.m_Bindings)
			{
				if (binding != null && binding.IsValid(effect)) binding.UpdateBinding(effect);
			}
		}
		UpdateBounds();
		return true;
	}

	private void UpdateBounds()
	{
		// VFXの範囲はRendererではなく、InitializeのBoundsへ接続したGraphプロパティで更新します。
		for (int index = 0; index < m_Effects.Length; index++)
		{
			VisualEffect effect = m_Effects[index];
			if (effect == null || !effect.HasVector3(m_BoundsCenterId) || !effect.HasVector3(m_BoundsSizeId)) continue;
			Transform effectTransform = effect.transform;
			Bounds bounds = new Bounds(effectTransform.InverseTransformPoint(m_StartPoint.position), Vector3.zero);
			bounds.Encapsulate(effectTransform.InverseTransformPoint(m_ControlPoint2.position));
			bounds.Encapsulate(effectTransform.InverseTransformPoint(m_ControlPoint3.position));
			bounds.Encapsulate(effectTransform.InverseTransformPoint(m_EndPoint.position));
			bounds.Expand(m_BoundsPadding[index]);
			effect.SetVector3(m_BoundsCenterId, bounds.center);
			effect.SetVector3(m_BoundsSizeId, bounds.size);
		}
	}
}
