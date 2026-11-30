using System;

namespace GAT
{
	[Serializable]
	public struct Handle : IEquatable<Handle>
	{
		public ushort stableIndex;

		public static readonly Handle Null = new Handle
		{
			stableIndex = ushort.MaxValue
		};

		public bool isNull => stableIndex == ushort.MaxValue;

		public bool Equals(Handle other)
		{
			return stableIndex == other.stableIndex;
		}

		public override bool Equals(object obj)
		{
			if (obj is Handle other)
			{
				return Equals(other);
			}
			return false;
		}

		public override int GetHashCode()
		{
			return stableIndex;
		}

		public static bool operator ==(Handle a, Handle b)
		{
			return a.stableIndex == b.stableIndex;
		}

		public static bool operator !=(Handle a, Handle b)
		{
			return a.stableIndex != b.stableIndex;
		}

		public override string ToString()
		{
			return $"Handle({stableIndex})";
		}
	}
}
