using System.Collections.Generic;

/// <summary>
/// 個人別の達成通知を1課題につき1件保留し、試合進行のUpdateで取り出します。
/// ボールの射出処理や引き寄せCoroutineの実行中に次の課題へ移行しないための管理です。
/// </summary>
internal sealed class TutorialConditionRunner
{
	private readonly Dictionary<ulong, (uint Sequence, int StepIndex)> m_Pending =
		new Dictionary<ulong, (uint, int)>();

	public void QueueCompletion(ulong clientId, uint sequence, int stepIndex)
	{
		m_Pending[clientId] = (sequence, stepIndex);
	}

	public bool TryConsumeCompletion(ulong clientId, uint sequence, int stepIndex)
	{
		if (!m_Pending.TryGetValue(clientId, out var pending)) return false;
		m_Pending.Remove(clientId);
		return pending.Sequence == sequence && pending.StepIndex == stepIndex;
	}

	public void Remove(ulong clientId)
	{
		m_Pending.Remove(clientId);
	}

	public void Clear()
	{
		m_Pending.Clear();
	}
}
