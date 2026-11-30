using System.Collections.Generic;

namespace GAT
{
	public sealed class CommandOwnershipToken
	{
		private readonly List<ushort> _stableIndices = new List<ushort>();

		public CommandOwnershipKind Kind { get; }

		public bool IsActive { get; internal set; }

		public int AgentCount => _stableIndices.Count;

		public IReadOnlyList<ushort> StableIndices => _stableIndices;

		internal CommandOwnershipLedger Ledger { get; }

		internal bool CountsTowardWorkerAvailability { get; set; }

		internal int ActiveListIndex { get; set; } = -1;

		internal ushort CommandSlotIndex { get; set; } = ushort.MaxValue;

		internal List<ushort> StableIndicesInternal => _stableIndices;

		internal CommandOwnershipToken(CommandOwnershipLedger ledger, CommandOwnershipKind kind)
		{
			Ledger = ledger;
			Kind = kind;
			IsActive = true;
		}
	}
}
