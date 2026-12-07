namespace SoundSystem
{
	/// <summary>
	/// 再生を開始した1音を、後から指定して止めるための識別子です。
	/// </summary>
	/// <remarks>
	/// 発行元、音源の番号、貸し出した回数の組で再生を識別します。
	/// 同じ音源を別の音に再利用しても、以前の停止指示は届きません。
	/// </remarks>
	public readonly struct SoundHandle : System.IEquatable<SoundHandle>
	{
		internal object Owner { get; }
		internal int Slot { get; }
		internal ulong Generation { get; }

		/// <summary>再生開始時に識別子が発行されたかを示します。現在も再生中かは示しません。</summary>
		public bool IsValid => Owner != null;

		public bool Equals(SoundHandle other) =>
			ReferenceEquals(Owner, other.Owner) && Slot == other.Slot && Generation == other.Generation;

		public override bool Equals(object obj) => obj is SoundHandle other && Equals(other);

		public override int GetHashCode() => System.HashCode.Combine(Owner, Slot, Generation);

		internal SoundHandle(object owner, int slot, ulong generation)
		{
			Owner = owner;
			Slot = slot;
			Generation = generation;
		}
	}
}
