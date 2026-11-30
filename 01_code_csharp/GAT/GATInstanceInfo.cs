using UnityEngine;

namespace GAT
{
	public readonly struct GATInstanceInfo
	{
		public const byte DefaultSpeedIndex = 0;

		public readonly uint info;

		public byte flowFieldIndex => (byte)(info & 0xFF);

		public byte movementIndexXZ => (byte)((info >> 8) & 0xF);

		public byte speedIndex => (byte)((info >> 12) & 3);

		public bool slowMovement => (info & 0x4000) != 0;

		public bool isSwimming => (info & 0x8000) != 0;

		public Faction faction => (Faction)((info >> 16) & 7);

		public byte factionRaw => (byte)((info >> 16) & 7);

		public byte hunger => (byte)((info >> 19) & 1);

		public byte health => (byte)((info >> 20) & 0xF);

		public byte iconIndex => (byte)((info >> 24) & 0xF);

		public bool continueFollow => (info & 0x80000000u) != 0;

		public GATInstanceInfo(byte _flowFieldIndex, Faction faction, Vector2 movementDirectionXZ, byte _speedIndex, byte hunger, byte health, byte iconIndex = 0, bool _continueFollow = false)
		{
			info = (uint)((_flowFieldIndex & 0xFF) | ((MovementIndexXZ(movementDirectionXZ) & 0xF) << 8) | ((_speedIndex & 3) << 12)) | ((uint)(faction & Faction.UNUSED_5) << 16) | (uint)((hunger & 1) << 19) | (uint)((health & 0xF) << 20) | (uint)((iconIndex & 0xF) << 24) | (uint)(_continueFollow ? int.MinValue : 0);
		}

		public GATInstanceInfo(uint packedInfo)
		{
			info = packedInfo;
		}

		public static int MovementIndexXZ(Vector2 xz)
		{
			float num = Mathf.Abs(xz.x);
			float num2 = Mathf.Abs(xz.y);
			if (num + num2 < 1E-05f)
			{
				return 0;
			}
			if (num2 < num * 0.41421357f)
			{
				if (!(xz.x > 0f))
				{
					return 2;
				}
				return 1;
			}
			if (num < num2 * 0.41421357f)
			{
				if (!(xz.y > 0f))
				{
					return 6;
				}
				return 5;
			}
			if (!(xz.x > 0f))
			{
				if (!(xz.y > 0f))
				{
					return 10;
				}
				return 9;
			}
			if (!(xz.y > 0f))
			{
				return 8;
			}
			return 7;
		}
	}
}
