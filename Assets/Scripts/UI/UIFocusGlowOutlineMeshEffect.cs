using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Sprites;
using UnityEngine.UI;

/// <summary>
/// UIFocusGlowOutlineの単色発光アウトライン描画向けに、メッシュ頂点とUVを外側へ拡張し、
/// スプライトの有効UV範囲およびサンプル幅をTEXCOORD1/TEXCOORD2へ供給するメッシュエフェクト。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Graphic))]
public sealed class UIFocusGlowOutlineMeshEffect : BaseMeshEffect
{
	private const float m_MinEdgeEpsilon = 0.01f;
	private const float m_MinPadding = 0.5f;

	private readonly List<UIVertex> m_VertexBuffer = new List<UIVertex>();
	private Vector2 m_OutlineDistance;
	private Canvas m_CachedCanvas;

	/// <summary>
	/// アウトライン拡張幅(ピクセル単位)を更新し、メッシュの再構築を要求します。
	/// </summary>
	public void SetOutlineDistance(Vector2 outlineDistance)
	{
		if (m_OutlineDistance == outlineDistance)
		{
			return;
		}

		m_OutlineDistance = outlineDistance;
		if (graphic != null)
		{
			graphic.SetVerticesDirty();
		}
	}

	protected override void OnEnable()
	{
		base.OnEnable();
		EnsureCanvasShaderChannels();
	}

	public override void ModifyMesh(VertexHelper vh)
	{
		if (!IsActive() || vh == null || vh.currentVertCount == 0)
		{
			return;
		}

		EnsureCanvasShaderChannels();

		m_VertexBuffer.Clear();
		vh.GetUIVertexStream(m_VertexBuffer);
		if (m_VertexBuffer.Count < 3)
		{
			return;
		}

		ComputeBounds(
			m_VertexBuffer,
			out float minX,
			out float minY,
			out float maxX,
			out float maxY);

		float totalWidth = maxX - minX;
		float totalHeight = maxY - minY;
		if (totalWidth <= m_MinEdgeEpsilon || totalHeight <= m_MinEdgeEpsilon)
		{
			return;
		}

		Vector4 outerUv = ResolveOuterUv();
		float fallbackDuDx = (outerUv.z - outerUv.x) / totalWidth;
		float fallbackDvDy = (outerUv.w - outerUv.y) / totalHeight;

		float padX = Mathf.Max(m_MinPadding, Mathf.Abs(m_OutlineDistance.x));
		float padY = Mathf.Max(m_MinPadding, Mathf.Abs(m_OutlineDistance.y));

		int triCount = m_VertexBuffer.Count / 3;
		for (int t = 0; t < triCount; t++)
		{
			int i0 = t * 3;
			int i1 = i0 + 1;
			int i2 = i0 + 2;

			UIVertex v0 = m_VertexBuffer[i0];
			UIVertex v1 = m_VertexBuffer[i1];
			UIVertex v2 = m_VertexBuffer[i2];

			ComputeTriangleUvGradient(
				v0,
				v1,
				v2,
				fallbackDuDx,
				fallbackDvDy,
				out float duDx,
				out float dvDy);

			Vector4 stepUv = new Vector4(
				Mathf.Abs(duDx) * padX,
				Mathf.Abs(dvDy) * padY,
				0f,
				0f);

			m_VertexBuffer[i0] = ExpandVertex(v0, minX, minY, maxX, maxY, padX, padY, duDx, dvDy, outerUv, stepUv);
			m_VertexBuffer[i1] = ExpandVertex(v1, minX, minY, maxX, maxY, padX, padY, duDx, dvDy, outerUv, stepUv);
			m_VertexBuffer[i2] = ExpandVertex(v2, minX, minY, maxX, maxY, padX, padY, duDx, dvDy, outerUv, stepUv);
		}

		vh.Clear();
		vh.AddUIVertexTriangleStream(m_VertexBuffer);
	}

	private void EnsureCanvasShaderChannels()
	{
		if (m_CachedCanvas == null && graphic != null)
		{
			m_CachedCanvas = graphic.canvas;
		}

		if (m_CachedCanvas == null)
		{
			m_CachedCanvas = GetComponentInParent<Canvas>();
		}

		if (m_CachedCanvas != null)
		{
			AdditionalCanvasShaderChannels required =
				AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2;
			if ((m_CachedCanvas.additionalShaderChannels & required) != required)
			{
				m_CachedCanvas.additionalShaderChannels |= required;
			}
		}
	}

	private Vector4 ResolveOuterUv()
	{
		Image image = graphic as Image;
		if (image != null && image.overrideSprite != null)
		{
			return DataUtility.GetOuterUV(image.overrideSprite);
		}

		return new Vector4(0f, 0f, 1f, 1f);
	}

	private static void ComputeBounds(
		List<UIVertex> vertices,
		out float minX,
		out float minY,
		out float maxX,
		out float maxY)
	{
		minX = float.MaxValue;
		minY = float.MaxValue;
		maxX = float.MinValue;
		maxY = float.MinValue;

		for (int i = 0; i < vertices.Count; i++)
		{
			Vector3 pos = vertices[i].position;
			if (pos.x < minX) minX = pos.x;
			if (pos.y < minY) minY = pos.y;
			if (pos.x > maxX) maxX = pos.x;
			if (pos.y > maxY) maxY = pos.y;
		}
	}

	private static void ComputeTriangleUvGradient(
		UIVertex v0,
		UIVertex v1,
		UIVertex v2,
		float fallbackDuDx,
		float fallbackDvDy,
		out float duDx,
		out float dvDy)
	{
		duDx = fallbackDuDx;
		dvDy = fallbackDvDy;

		float bestDxSpan = 0f;
		float bestDySpan = 0f;

		TryUpdateGradientFromEdge(v0, v1, ref bestDxSpan, ref bestDySpan, ref duDx, ref dvDy);
		TryUpdateGradientFromEdge(v1, v2, ref bestDxSpan, ref bestDySpan, ref duDx, ref dvDy);
		TryUpdateGradientFromEdge(v2, v0, ref bestDxSpan, ref bestDySpan, ref duDx, ref dvDy);
	}

	private static void TryUpdateGradientFromEdge(
		UIVertex a,
		UIVertex b,
		ref float bestDxSpan,
		ref float bestDySpan,
		ref float duDx,
		ref float dvDy)
	{
		float dx = b.position.x - a.position.x;
		float dy = b.position.y - a.position.y;
		float absDx = Mathf.Abs(dx);
		float absDy = Mathf.Abs(dy);

		if (absDx > m_MinEdgeEpsilon && absDy <= m_MinEdgeEpsilon && absDx > bestDxSpan)
		{
			bestDxSpan = absDx;
			duDx = (b.uv0.x - a.uv0.x) / dx;
		}

		if (absDy > m_MinEdgeEpsilon && absDx <= m_MinEdgeEpsilon && absDy > bestDySpan)
		{
			bestDySpan = absDy;
			dvDy = (b.uv0.y - a.uv0.y) / dy;
		}
	}

	private static UIVertex ExpandVertex(
		UIVertex vertex,
		float minX,
		float minY,
		float maxX,
		float maxY,
		float padX,
		float padY,
		float duDx,
		float dvDy,
		Vector4 outerUv,
		Vector4 stepUv)
	{
		float deltaX = 0f;
		if (vertex.position.x <= minX + m_MinEdgeEpsilon)
		{
			deltaX = -padX;
		}
		else if (vertex.position.x >= maxX - m_MinEdgeEpsilon)
		{
			deltaX = padX;
		}

		float deltaY = 0f;
		if (vertex.position.y <= minY + m_MinEdgeEpsilon)
		{
			deltaY = -padY;
		}
		else if (vertex.position.y >= maxY - m_MinEdgeEpsilon)
		{
			deltaY = padY;
		}

		vertex.position.x += deltaX;
		vertex.position.y += deltaY;

		Vector4 uv0 = vertex.uv0;
		uv0.x += deltaX * duDx;
		uv0.y += deltaY * dvDy;
		vertex.uv0 = uv0;

		vertex.uv1 = outerUv;
		vertex.uv2 = stepUv;
		return vertex;
	}
}
