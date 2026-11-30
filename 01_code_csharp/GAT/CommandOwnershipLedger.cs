using System;
using System.Collections.Generic;

namespace GAT
{
	public sealed class CommandOwnershipLedger
	{
		public const int StableHandleCapacity = 65536;

		private const ushort LockMask = 32768;

		private const ushort OwnerMask = 32767;

		private const ushort NoOwner = 32767;

		private readonly ushort[] _ownerByStableIndex = CreateOwnerTable();

		private readonly List<CommandOwnershipToken> _activeCommands = new List<CommandOwnershipToken>();

		private readonly List<CommandOwnershipToken> _commandsBySlot = new List<CommandOwnershipToken>();

		private readonly Stack<ushort> _freeCommandSlots = new Stack<ushort>();

		private readonly HashSet<ushort> _inputSet = new HashSet<ushort>();

		private readonly List<ushort> _inputIndices = new List<ushort>();

		public bool TryAcquire(CommandOwnershipKind kind, Handle[] handles, out CommandOwnershipToken token)
		{
			token = null;
			if (!CollectUniqueIndices(handles))
			{
				return false;
			}
			return TryAcquireCollected(kind, out token);
		}

		internal bool TryAcquireEmpty(CommandOwnershipKind kind, out CommandOwnershipToken token)
		{
			_inputSet.Clear();
			_inputIndices.Clear();
			return TryAcquireCollected(kind, out token);
		}

		private bool TryAcquireCollected(CommandOwnershipKind kind, out CommandOwnershipToken token)
		{
			token = null;
			for (int i = 0; i < _inputIndices.Count; i++)
			{
				if (IsLocked(_inputIndices[i]) || GetOwner(_inputIndices[i]) != null)
				{
					return false;
				}
			}
			token = new CommandOwnershipToken(this, kind);
			if (!TryAllocateCommandSlot(token, out var commandSlot))
			{
				token = null;
				return false;
			}
			token.CommandSlotIndex = commandSlot;
			token.ActiveListIndex = _activeCommands.Count;
			_activeCommands.Add(token);
			for (int j = 0; j < _inputIndices.Count; j++)
			{
				ushort num = _inputIndices[j];
				SetOwner(num, commandSlot);
				token.StableIndicesInternal.Add(num);
			}
			return true;
		}

		public bool TryAdd(CommandOwnershipToken token, Handle[] handles)
		{
			if (!IsCurrent(token) || !CollectUniqueIndices(handles))
			{
				return false;
			}
			for (int i = 0; i < _inputIndices.Count; i++)
			{
				ushort stableIndex = _inputIndices[i];
				if (IsLocked(stableIndex))
				{
					return false;
				}
				CommandOwnershipToken owner = GetOwner(stableIndex);
				if (owner != null && owner != token)
				{
					return false;
				}
			}
			for (int j = 0; j < _inputIndices.Count; j++)
			{
				ushort num = _inputIndices[j];
				if (GetOwner(num) != token)
				{
					SetOwner(num, token.CommandSlotIndex);
					token.StableIndicesInternal.Add(num);
				}
			}
			return true;
		}

		public bool TryRemove(CommandOwnershipToken token, Handle[] handles)
		{
			int lockedCount;
			return TryRemove(token, handles, out lockedCount);
		}

		internal bool TryRemove(CommandOwnershipToken token, Handle[] handles, out int lockedCount)
		{
			lockedCount = 0;
			if (!IsCurrent(token) || !CollectUniqueIndices(handles))
			{
				return false;
			}
			for (int i = 0; i < _inputIndices.Count; i++)
			{
				if (GetOwner(_inputIndices[i]) != token)
				{
					return false;
				}
			}
			for (int j = 0; j < _inputIndices.Count; j++)
			{
				if (IsLocked(_inputIndices[j]))
				{
					lockedCount++;
				}
				SetOwner(_inputIndices[j], 32767);
			}
			RemoveStableIndices(token, _inputSet);
			return true;
		}

		public bool TryTransfer(CommandOwnershipToken source, CommandOwnershipToken destination, Handle[] handles)
		{
			if (!IsCurrent(source) || !IsCurrent(destination) || source == destination || !CollectUniqueIndices(handles))
			{
				return false;
			}
			for (int i = 0; i < _inputIndices.Count; i++)
			{
				if (GetOwner(_inputIndices[i]) != source)
				{
					return false;
				}
			}
			for (int j = 0; j < _inputIndices.Count; j++)
			{
				ushort num = _inputIndices[j];
				SetOwner(num, destination.CommandSlotIndex);
				destination.StableIndicesInternal.Add(num);
			}
			RemoveStableIndices(source, _inputSet);
			return true;
		}

		internal bool TryTransferAll(CommandOwnershipToken source, CommandOwnershipToken destination)
		{
			if (!IsCurrent(source) || !IsCurrent(destination) || source == destination || source.StableIndicesInternal.Count == 0)
			{
				return false;
			}
			List<ushort> stableIndicesInternal = source.StableIndicesInternal;
			for (int i = 0; i < stableIndicesInternal.Count; i++)
			{
				if (GetOwner(stableIndicesInternal[i]) != source)
				{
					return false;
				}
			}
			for (int j = 0; j < stableIndicesInternal.Count; j++)
			{
				ushort num = stableIndicesInternal[j];
				SetOwner(num, destination.CommandSlotIndex);
				destination.StableIndicesInternal.Add(num);
			}
			stableIndicesInternal.Clear();
			return true;
		}

		public bool ReleaseCommandOwnership(CommandOwnershipToken token)
		{
			if (!IsCurrent(token))
			{
				return false;
			}
			for (int i = 0; i < token.StableIndicesInternal.Count; i++)
			{
				ushort stableIndex = token.StableIndicesInternal[i];
				if (GetOwner(stableIndex) == token)
				{
					SetOwner(stableIndex, 32767);
				}
			}
			token.StableIndicesInternal.Clear();
			Deactivate(token);
			return true;
		}

		public bool TryRemoveHandle(Handle handle, out CommandOwnershipToken token, out bool wasLocked)
		{
			token = null;
			wasLocked = false;
			if (handle.isNull)
			{
				return false;
			}
			ushort stableIndex = handle.stableIndex;
			token = GetOwner(stableIndex);
			wasLocked = IsLocked(stableIndex);
			if (token == null && !wasLocked)
			{
				return false;
			}
			_ownerByStableIndex[stableIndex] = 32767;
			if (token == null || !IsCurrent(token))
			{
				return true;
			}
			RemoveStableIndex(token, stableIndex);
			return true;
		}

		public void Reset()
		{
			for (int i = 0; i < _activeCommands.Count; i++)
			{
				CommandOwnershipToken commandOwnershipToken = _activeCommands[i];
				commandOwnershipToken.StableIndicesInternal.Clear();
				commandOwnershipToken.IsActive = false;
				commandOwnershipToken.ActiveListIndex = -1;
				commandOwnershipToken.CommandSlotIndex = 32767;
			}
			Array.Fill(_ownerByStableIndex, (ushort)32767);
			_activeCommands.Clear();
			_commandsBySlot.Clear();
			_freeCommandSlots.Clear();
			_inputSet.Clear();
			_inputIndices.Clear();
		}

		private bool CollectUniqueIndices(Handle[] handles)
		{
			_inputSet.Clear();
			_inputIndices.Clear();
			if (handles == null || handles.Length == 0)
			{
				return false;
			}
			for (int i = 0; i < handles.Length; i++)
			{
				Handle handle = handles[i];
				if (!handle.isNull && _inputSet.Add(handle.stableIndex))
				{
					_inputIndices.Add(handle.stableIndex);
				}
			}
			return _inputIndices.Count > 0;
		}

		private bool IsCurrent(CommandOwnershipToken token)
		{
			if (token != null && token.IsActive && token.Ledger == this && token.ActiveListIndex >= 0 && token.ActiveListIndex < _activeCommands.Count && _activeCommands[token.ActiveListIndex] == token && token.CommandSlotIndex != 32767 && token.CommandSlotIndex < _commandsBySlot.Count)
			{
				return _commandsBySlot[token.CommandSlotIndex] == token;
			}
			return false;
		}

		private static ushort[] CreateOwnerTable()
		{
			ushort[] array = new ushort[65536];
			Array.Fill(array, (ushort)32767);
			return array;
		}

		internal CommandOwnershipToken GetOwner(ushort stableIndex)
		{
			ushort num = (ushort)(_ownerByStableIndex[stableIndex] & 0x7FFF);
			if (num == 32767 || num >= _commandsBySlot.Count)
			{
				return null;
			}
			return _commandsBySlot[num];
		}

		internal bool IsLocked(ushort stableIndex)
		{
			return (_ownerByStableIndex[stableIndex] & 0x8000) != 0;
		}

		internal void SetLocked(ushort stableIndex, bool locked)
		{
			if (locked)
			{
				_ownerByStableIndex[stableIndex] |= 32768;
			}
			else
			{
				_ownerByStableIndex[stableIndex] &= 32767;
			}
		}

		internal void ClearLocks()
		{
			for (int i = 0; i < _ownerByStableIndex.Length; i++)
			{
				_ownerByStableIndex[i] &= 32767;
			}
		}

		private void SetOwner(ushort stableIndex, ushort commandSlot)
		{
			_ownerByStableIndex[stableIndex] = (ushort)((_ownerByStableIndex[stableIndex] & 0x8000) | (commandSlot & 0x7FFF));
		}

		private bool TryAllocateCommandSlot(CommandOwnershipToken token, out ushort commandSlot)
		{
			if (_freeCommandSlots.Count > 0)
			{
				commandSlot = _freeCommandSlots.Pop();
				_commandsBySlot[commandSlot] = token;
				return true;
			}
			if (_commandsBySlot.Count >= 32767)
			{
				commandSlot = 32767;
				return false;
			}
			commandSlot = (ushort)_commandsBySlot.Count;
			_commandsBySlot.Add(token);
			return true;
		}

		private void RemoveStableIndices(CommandOwnershipToken token, HashSet<ushort> stableIndices)
		{
			List<ushort> stableIndicesInternal = token.StableIndicesInternal;
			for (int num = stableIndicesInternal.Count - 1; num >= 0; num--)
			{
				if (stableIndices.Contains(stableIndicesInternal[num]))
				{
					stableIndicesInternal.RemoveAt(num);
				}
			}
		}

		private static void RemoveStableIndex(CommandOwnershipToken token, ushort stableIndex)
		{
			List<ushort> stableIndicesInternal = token.StableIndicesInternal;
			for (int num = stableIndicesInternal.Count - 1; num >= 0; num--)
			{
				if (stableIndicesInternal[num] == stableIndex)
				{
					stableIndicesInternal.RemoveAt(num);
					break;
				}
			}
		}

		private void Deactivate(CommandOwnershipToken token)
		{
			ushort commandSlotIndex = token.CommandSlotIndex;
			int activeListIndex = token.ActiveListIndex;
			int num = _activeCommands.Count - 1;
			if (activeListIndex != num)
			{
				CommandOwnershipToken commandOwnershipToken = _activeCommands[num];
				_activeCommands[activeListIndex] = commandOwnershipToken;
				commandOwnershipToken.ActiveListIndex = activeListIndex;
			}
			_activeCommands.RemoveAt(num);
			_commandsBySlot[commandSlotIndex] = null;
			_freeCommandSlots.Push(commandSlotIndex);
			token.ActiveListIndex = -1;
			token.CommandSlotIndex = 32767;
			token.IsActive = false;
		}
	}
}
