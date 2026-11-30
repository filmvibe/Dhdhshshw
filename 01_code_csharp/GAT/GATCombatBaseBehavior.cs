using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace GAT
{
	public abstract class GATCombatBaseBehavior : MonoBehaviour
	{
		protected struct CombatState
		{
			public uint srcStableIndex;

			public float lastAttackTime;
		}

		protected struct CombatEventGPU
		{
			public Vector3 srcHeadPos;

			public int packed;

			public uint targetHandleIdx;

			public Handle sourceHandle => new Handle
			{
				stableIndex = (ushort)(packed & 0xFFFF)
			};

			public CombatEventType eventType => (CombatEventType)((packed >> 16) & 0xFFFF);

			public Handle targetHandle
			{
				get
				{
					ushort num = (ushort)(targetHandleIdx & 0xFFFF);
					if (num != ushort.MaxValue)
					{
						return new Handle
						{
							stableIndex = num
						};
					}
					return Handle.Null;
				}
			}

			public Faction targetFaction => (Faction)((targetHandleIdx >> 16) & 7);
		}

		protected struct PendingAttackAnimation
		{
			public Handle source;

			public Handle target;

			public AnimationEnum animationType;
		}

		protected enum CombatEventType
		{
			RemoveTarget = 0,
			Attack = 1,
			CantReachAbove = 2
		}

		private struct CombatSlot
		{
			public Handle source;

			public AttackSession session;
		}

		private sealed class CombatTemplateGroup
		{
			public readonly int templateIndex;

			public readonly List<CombatSlot> slots = new List<CombatSlot>();

			public ComputeBuffer combatStatesBuffer;

			public ComputeBuffer sourcePhysBuffer;

			public int uploadedCount;

			public bool needsRebuild;

			public int Count => slots.Count;

			public CombatTemplateGroup(int templateIndex)
			{
				this.templateIndex = templateIndex;
			}
		}

		private struct CombatSlotReference
		{
			public CombatTemplateGroup group;

			public int index;

			public CombatSlotReference(CombatTemplateGroup group, int index)
			{
				this.group = group;
				this.index = index;
			}
		}

		[SerializeField]
		protected ComputeShader combatShader;

		[SerializeField]
		protected float combatYHeight = 0.5f;

		[SerializeField]
		protected float attackInterval = 1.5f;

		protected bool _dirty;

		protected bool _readbackPending;

		private readonly ComputeBufferPool _combatStatePool = ComputeBufferPool.GetShared(8, ComputeBufferType.Default);

		private readonly ComputeBufferPool _sourcePhysicalPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Default);

		private readonly ComputeBufferPool _combatEventPool = ComputeBufferPool.GetShared(Marshal.SizeOf<CombatEventGPU>(), ComputeBufferType.Append);

		protected ComputeBuffer _combatEventAppendBuffer;

		protected ComputeBuffer _combatEventCountBuffer;

		protected readonly ComputeBufferPool _combatEventCountPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Raw);

		protected readonly List<PendingAttackAnimation> _pendingAttackAnimation = new List<PendingAttackAnimation>();

		private readonly Dictionary<Handle, Handle> _activeAttackAnimationTargets = new Dictionary<Handle, Handle>();

		protected int _combatKernel = -1;

		private readonly HashSet<AttackSession> _activeAttackSessions = new HashSet<AttackSession>();

		private readonly Dictionary<Handle, float> _preventedAttackers = new Dictionary<Handle, float>();

		private readonly Dictionary<Handle, CombatSlotReference> _sourceSlotReferences = new Dictionary<Handle, CombatSlotReference>();

		private readonly Dictionary<int, CombatTemplateGroup> _combatGroupsByTemplate = new Dictionary<int, CombatTemplateGroup>();

		private readonly List<CombatTemplateGroup> _combatTemplateGroups = new List<CombatTemplateGroup>();

		private int _activeSourceCount;

		private int _combatStateVersion;

		private int _readbackGeneration;

		private int _pendingReadbackGeneration = -1;

		protected abstract string KernelName { get; }

		protected abstract int CombatStatesBufferID { get; }

		public int ActiveSourceCount => _activeSourceCount;

		protected virtual void OnSourcesAdded(Handle[] sources, Handle target, Vector3? lastKnownTargetPosHint)
		{
		}

		protected virtual void OnSourcesRemovedFromTarget(Handle[] sources, Handle target)
		{
		}

		protected virtual bool CanAddSource(Handle source)
		{
			return true;
		}

		protected virtual void BindExtraShaderData()
		{
		}

		public bool VisitActiveCombatGroups(Action<ComputeBuffer, int, Faction> visitor)
		{
			if (visitor == null || _dirty || _combatTemplateGroups.Count == 0)
			{
				return false;
			}
			for (int i = 0; i < _combatTemplateGroups.Count; i++)
			{
				CombatTemplateGroup combatTemplateGroup = _combatTemplateGroups[i];
				Template template = World.gat?.GetTemplate(combatTemplateGroup.templateIndex);
				if (!(template == null) && combatTemplateGroup.sourcePhysBuffer != null && combatTemplateGroup.Count > 0 && combatTemplateGroup.uploadedCount > 0)
				{
					int a = Mathf.Min(combatTemplateGroup.Count, combatTemplateGroup.uploadedCount);
					a = Mathf.Min(a, combatTemplateGroup.sourcePhysBuffer.count);
					if (a > 0)
					{
						visitor(combatTemplateGroup.sourcePhysBuffer, a, template.faction);
					}
				}
			}
			return true;
		}

		protected virtual void Awake()
		{
			if (combatShader != null)
			{
				_combatKernel = combatShader.FindKernel(KernelName);
			}
		}

		protected virtual void OnEnable()
		{
			if (World.bufferRelayoutUtil != null)
			{
				World.bufferRelayoutUtil.onRelayout += OnRelayout;
			}
			if (World.gat != null)
			{
				World.gat.onHandleDeleted += OnHandleDeleted;
			}
		}

		protected virtual void OnDisable()
		{
			if (World.bufferRelayoutUtil != null)
			{
				World.bufferRelayoutUtil.onRelayout -= OnRelayout;
			}
			if (World.gat != null)
			{
				World.gat.onHandleDeleted -= OnHandleDeleted;
			}
			_combatStateVersion++;
			_readbackGeneration++;
			ReleaseAttackSessions();
			ReleaseBuffers();
			_combatGroupsByTemplate.Clear();
			_combatTemplateGroups.Clear();
			_activeSourceCount = 0;
			_pendingAttackAnimation.Clear();
			_activeAttackAnimationTargets.Clear();
			_preventedAttackers.Clear();
			_dirty = true;
			_readbackPending = false;
			_pendingReadbackGeneration = -1;
		}

		private void OnHandleDeleted(Handle handle, DeletionReason reason)
		{
			_preventedAttackers.Remove(handle);
			if (_activeAttackSessions.Count == 0)
			{
				return;
			}
			AttackSession[] array = new AttackSession[_activeAttackSessions.Count];
			int num = 0;
			foreach (AttackSession activeAttackSession in _activeAttackSessions)
			{
				if (activeAttackSession != null && activeAttackSession.TargetHandle == handle)
				{
					array[num++] = activeAttackSession;
				}
			}
			for (int i = 0; i < num; i++)
			{
				StopAttackSession(array[i]);
			}
		}

		protected virtual void OnDestroy()
		{
			_combatStateVersion++;
			_readbackGeneration++;
			ReleaseAttackSessions();
			ReleaseBuffers();
		}

		protected virtual void Update()
		{
			if (_pendingAttackAnimation.Count > 0)
			{
				FlushPendingAttackAnimations();
				_pendingAttackAnimation.Clear();
			}
			if (!_readbackPending)
			{
				if (_dirty && World.gat != null)
				{
					RebuildBuffers();
				}
				if (_activeSourceCount != 0 && !(combatShader == null) && _combatKernel >= 0 && !(World.gat == null))
				{
					DispatchCombat();
				}
			}
		}

		public virtual AttackSession Attack(Handle[] sources, Handle target, int templateIndex, Vector3? lastKnownTargetPosHint = null, Action<AttackSession, Handle[]> onReady = null, Action<AttackSession> onStopped = null, CommandOwnershipKind ownershipKind = CommandOwnershipKind.Attack)
		{
			if (World.gat == null || World.gat.GetTemplate(templateIndex) == null || !World.gat.IsHandleValid(target) || sources == null || sources.Length == 0)
			{
				return null;
			}
			AttackSession session = new AttackSession(target, lastKnownTargetPosHint);
			_activeAttackSessions.Add(session);
			if (onStopped != null)
			{
				session.onStopped += onStopped;
			}
			List<Handle> list = new List<Handle>(sources.Length);
			foreach (Handle handle in sources)
			{
				if (!IsAttackerPrevented(handle) && CanAddSource(handle) && World.gat.IsHandleValid(handle))
				{
					CommandOwnershipService commandOwnershipService = World.commandOwnershipService;
					if (((object)commandOwnershipService == null || !commandOwnershipService.IsCommandLocked(handle)) && World.gat.GetTemplateIndexFromHandle(handle) == templateIndex && RegisterAttack(handle, target, session, templateIndex))
					{
						list.Add(handle);
					}
				}
			}
			if (list.Count == 0)
			{
				_activeAttackSessions.Remove(session);
				return null;
			}
			Handle[] agents = list.ToArray();
			CommandAgentGroup commandAgentGroup = CommandAgentGroup.Create(ownershipKind, agents, target, (CommandAgentGroup readyGroup) =>
			{
				if (!session.IsStopped && _activeAttackSessions.Contains(session))
				{
					Handle[] agentSnapshot = readyGroup.GetAgentSnapshot();
					OnSourcesAdded(agentSnapshot, session.TargetHandle, session.LastKnownTargetPosHint);
					onReady?.Invoke(session, agentSnapshot);
				}
			}, () =>
			{
				OnAttackSessionStopped(session);
			}, templateIndex == (World.commandOwnershipService?.WorkerTemplateIndex ?? (-1)));
			session.AttachGroup(commandAgentGroup);
			if (session.IsStopped || !_activeAttackSessions.Contains(session))
			{
				return null;
			}
			_dirty = true;
			return session;
		}

		private bool RegisterAttack(Handle source, Handle target, AttackSession newSession, int templateIndex)
		{
			if (TryGetSourceSession(source, out var session))
			{
				if (session == newSession)
				{
					return false;
				}
				if (session.TargetHandle == target)
				{
					return false;
				}
				InvalidateAttackEvents(source);
				Handle targetHandle = session.TargetHandle;
				if (TryDetachSource(source, session))
				{
					OnSourcesRemovedFromTarget(new Handle[1] { source }, targetHandle);
					session.Group?.RemoveAgents(new Handle[1] { source });
					if (session.AgentCount == 0)
					{
						CompleteAttackSession(session);
					}
				}
			}
			CombatTemplateGroup orCreateCombatTemplateGroup = GetOrCreateCombatTemplateGroup(templateIndex);
			int count = orCreateCombatTemplateGroup.Count;
			orCreateCombatTemplateGroup.slots.Add(new CombatSlot
			{
				source = source,
				session = newSession
			});
			_sourceSlotReferences[source] = new CombatSlotReference(orCreateCombatTemplateGroup, count);
			_activeSourceCount++;
			_combatStateVersion++;
			return true;
		}

		public virtual void StopAttacking(CommandOwnershipToken owner)
		{
			if (owner != null && owner.AgentCount != 0)
			{
				Dictionary<AttackSession, List<Handle>> groupedSources = new Dictionary<AttackSession, List<Handle>>();
				IReadOnlyList<ushort> stableIndices = owner.StableIndices;
				for (int i = 0; i < stableIndices.Count; i++)
				{
					AddSourceToStopGroup(groupedSources, new Handle
					{
						stableIndex = stableIndices[i]
					});
				}
				StopGroupedSources(groupedSources);
			}
		}

		public void StopAttacking(Handle[] sources)
		{
			if (sources != null && sources.Length != 0)
			{
				Dictionary<AttackSession, List<Handle>> groupedSources = new Dictionary<AttackSession, List<Handle>>();
				for (int i = 0; i < sources.Length; i++)
				{
					AddSourceToStopGroup(groupedSources, sources[i]);
				}
				StopGroupedSources(groupedSources);
			}
		}

		public void PreventAttacker(Handle source, float duration)
		{
			if (!source.isNull && !(duration <= 0f))
			{
				float num = Time.time + duration;
				if (_preventedAttackers.TryGetValue(source, out var value))
				{
					_preventedAttackers[source] = Mathf.Max(value, num);
				}
				else
				{
					_preventedAttackers.Add(source, num);
				}
			}
		}

		private void StopGroupedSources(Dictionary<AttackSession, List<Handle>> groupedSources)
		{
			foreach (KeyValuePair<AttackSession, List<Handle>> groupedSource in groupedSources)
			{
				DetachSourcesFromSession(groupedSource.Key, groupedSource.Value, removeFromBehavior: true);
				if (groupedSource.Key.AgentCount == 0)
				{
					CompleteAttackSession(groupedSource.Key);
				}
			}
		}

		private void AddSourceToStopGroup(Dictionary<AttackSession, List<Handle>> groupedSources, Handle source)
		{
			if (TryGetSourceSession(source, out var session))
			{
				if (!groupedSources.TryGetValue(session, out var value))
				{
					value = new List<Handle>();
					groupedSources.Add(session, value);
				}
				value.Add(source);
			}
		}

		protected void StopAttacking(Handle source)
		{
			StopAttacking(new Handle[1] { source });
		}

		public void StopAttackSession(AttackSession session)
		{
			if (session != null && _activeAttackSessions.Contains(session))
			{
				List<Handle> sessionSources = GetSessionSources(session);
				DetachSourcesFromSession(session, sessionSources, removeFromBehavior: false);
				CompleteAttackSession(session);
			}
		}

		public void StopAttackSessions(CommandOwnershipKind ownershipKind)
		{
			if (_activeAttackSessions.Count == 0)
			{
				return;
			}
			AttackSession[] array = new AttackSession[_activeAttackSessions.Count];
			int num = 0;
			foreach (AttackSession activeAttackSession in _activeAttackSessions)
			{
				if (activeAttackSession != null && activeAttackSession.Group?.Ownership?.Kind == ownershipKind)
				{
					array[num++] = activeAttackSession;
				}
			}
			for (int i = 0; i < num; i++)
			{
				StopAttackSession(array[i]);
			}
		}

		private List<Handle> GetSessionSources(AttackSession session)
		{
			List<Handle> list = new List<Handle>(session?.AgentCount ?? 0);
			session?.CopyAgentSnapshotTo(list);
			return list;
		}

		private void DetachSourcesFromSession(AttackSession session, List<Handle> sources, bool removeFromBehavior, Handle? targetOverride = null)
		{
			if (session == null || sources == null || sources.Count == 0 || (session.Group == null && !targetOverride.HasValue))
			{
				return;
			}
			Handle target = targetOverride ?? session.TargetHandle;
			List<Handle> list = new List<Handle>(sources.Count);
			for (int i = 0; i < sources.Count; i++)
			{
				if (TryDetachSource(sources[i], session))
				{
					list.Add(sources[i]);
				}
			}
			if (list.Count != 0)
			{
				Handle[] array = list.ToArray();
				OnSourcesRemovedFromTarget(array, target);
				if (removeFromBehavior)
				{
					session.Group?.RemoveAgents(array);
				}
				_dirty = true;
			}
		}

		public bool IsAttackEventValid(Handle source, Handle target)
		{
			if (IsAttackingTarget(source, target) && _activeAttackAnimationTargets.TryGetValue(source, out var value))
			{
				return value == target;
			}
			return false;
		}

		public bool IsAssigned(Handle source)
		{
			if (TryGetSourceSession(source, out var session) && session != null)
			{
				return !session.IsStopped;
			}
			return false;
		}

		private bool IsAttackingTarget(Handle source, Handle target)
		{
			if (TryGetSourceSession(source, out var session) && session.Group != null)
			{
				return session.TargetHandle == target;
			}
			return false;
		}

		private bool TryGetSourceSession(Handle source, out AttackSession session)
		{
			session = null;
			if (!_sourceSlotReferences.TryGetValue(source, out var value))
			{
				return false;
			}
			if (value.group == null || value.index < 0 || value.index >= value.group.slots.Count)
			{
				return false;
			}
			session = value.group.slots[value.index].session;
			return session != null;
		}

		private bool IsAttackerPrevented(Handle source)
		{
			if (!_preventedAttackers.TryGetValue(source, out var value))
			{
				return false;
			}
			if (value > Time.time)
			{
				return true;
			}
			_preventedAttackers.Remove(source);
			return false;
		}

		private void OnAttackSessionStopped(AttackSession session)
		{
			if (_activeAttackSessions.Contains(session))
			{
				session.MarkStopped();
				DetachSourcesFromSession(session, GetSessionSources(session), removeFromBehavior: false, session.TargetHandle);
				CompleteAttackSession(session);
			}
		}

		private bool TryDetachSource(Handle source, AttackSession expectedSession)
		{
			if (!_sourceSlotReferences.TryGetValue(source, out var value))
			{
				return false;
			}
			if (value.group == null || value.index < 0 || value.index >= value.group.slots.Count)
			{
				return false;
			}
			AttackSession session = value.group.slots[value.index].session;
			if (expectedSession != null && session != expectedSession)
			{
				return false;
			}
			RemoveActiveSlot(source, value);
			InvalidateAttackEvents(source);
			return true;
		}

		private void RemoveActiveSlot(Handle source, CombatSlotReference reference)
		{
			CombatTemplateGroup combatTemplateGroup = reference.group;
			int index = reference.index;
			int num = combatTemplateGroup.Count - 1;
			CombatSlot value = combatTemplateGroup.slots[num];
			if (index != num)
			{
				combatTemplateGroup.slots[index] = value;
				_sourceSlotReferences[value.source] = new CombatSlotReference(combatTemplateGroup, index);
			}
			combatTemplateGroup.slots.RemoveAt(num);
			_sourceSlotReferences.Remove(source);
			_activeSourceCount--;
			_combatStateVersion++;
			combatTemplateGroup.needsRebuild = true;
		}

		private void CompleteAttackSession(AttackSession session)
		{
			if (session != null && _activeAttackSessions.Contains(session))
			{
				_activeAttackSessions.Remove(session);
				session.MarkStopped();
				session.Group?.Dispose();
				session.NotifyStopped();
				_dirty = true;
			}
		}

		private void ReleaseAttackSessions()
		{
			AttackSession[] array = new AttackSession[_activeAttackSessions.Count];
			_activeAttackSessions.CopyTo(array, 0);
			for (int i = 0; i < array.Length; i++)
			{
				StopAttackSession(array[i]);
			}
			_activeAttackSessions.Clear();
			_sourceSlotReferences.Clear();
		}

		protected virtual void OnRelayout(GAT.StructuralDelta delta)
		{
			if (delta == null || !delta.reallocated || delta.indexOffsets == null)
			{
				return;
			}
			for (int i = 0; i < _combatTemplateGroups.Count; i++)
			{
				CombatTemplateGroup combatTemplateGroup = _combatTemplateGroups[i];
				if (combatTemplateGroup.sourcePhysBuffer != null && combatTemplateGroup.uploadedCount > 0)
				{
					int count = Mathf.Min(combatTemplateGroup.uploadedCount, combatTemplateGroup.sourcePhysBuffer.count);
					World.bufferRelayoutUtil?.RemapPhysicalIndices(combatTemplateGroup.sourcePhysBuffer, count, delta.oldInstanceCount, delta.indexOffsets, 65535u);
				}
			}
		}

		private CombatTemplateGroup GetOrCreateCombatTemplateGroup(int templateIndex)
		{
			if (_combatGroupsByTemplate.TryGetValue(templateIndex, out var value))
			{
				return value;
			}
			value = new CombatTemplateGroup(templateIndex);
			_combatGroupsByTemplate.Add(templateIndex, value);
			int num = _combatTemplateGroups.Count;
			while (num > 0 && _combatTemplateGroups[num - 1].templateIndex > templateIndex)
			{
				num--;
			}
			_combatTemplateGroups.Insert(num, value);
			return value;
		}

		protected void RebuildBuffers()
		{
			_dirty = false;
			int num = 0;
			for (int num2 = _combatTemplateGroups.Count - 1; num2 >= 0; num2--)
			{
				CombatTemplateGroup combatTemplateGroup = _combatTemplateGroups[num2];
				if (combatTemplateGroup.Count == 0)
				{
					ReleaseGroupBuffers(combatTemplateGroup);
					_combatGroupsByTemplate.Remove(combatTemplateGroup.templateIndex);
					_combatTemplateGroups.RemoveAt(num2);
				}
				else
				{
					if (combatTemplateGroup.needsRebuild)
					{
						RebuildGroupBuffers(combatTemplateGroup);
					}
					else if (combatTemplateGroup.uploadedCount < combatTemplateGroup.Count)
					{
						AppendGroupBuffers(combatTemplateGroup);
					}
					num += combatTemplateGroup.Count;
				}
			}
			EnsureCombatEventBufferCapacity(num);
		}

		private void AppendGroupBuffers(CombatTemplateGroup group)
		{
			int uploadedCount = group.uploadedCount;
			int num = group.Count - uploadedCount;
			if (num > 0)
			{
				EnsureGroupBufferCapacity(group, group.Count);
				CombatState[] array = new CombatState[num];
				uint[] array2 = new uint[num];
				for (int i = 0; i < num; i++)
				{
					Handle source = group.slots[uploadedCount + i].source;
					CombatState combatState = new CombatState
					{
						srcStableIndex = source.stableIndex,
						lastAttackTime = Time.time - attackInterval
					};
					uint num2 = World.gat.ResolveHandle(source);
					array[i] = combatState;
					array2[i] = num2;
				}
				group.combatStatesBuffer.SetData(array, 0, uploadedCount, num);
				group.sourcePhysBuffer.SetData(array2, 0, uploadedCount, num);
				group.uploadedCount = group.Count;
			}
		}

		private void RebuildGroupBuffers(CombatTemplateGroup group)
		{
			Dictionary<uint, float> dictionary = new Dictionary<uint, float>(group.uploadedCount);
			if (group.uploadedCount > 0 && group.combatStatesBuffer != null)
			{
				CombatState[] array = new CombatState[group.uploadedCount];
				group.combatStatesBuffer.GetData(array);
				for (int i = 0; i < array.Length; i++)
				{
					dictionary[array[i].srcStableIndex] = array[i].lastAttackTime;
				}
			}
			CombatState[] array2 = new CombatState[group.Count];
			uint[] array3 = new uint[group.Count];
			for (int j = 0; j < group.Count; j++)
			{
				Handle source = group.slots[j].source;
				uint stableIndex = source.stableIndex;
				if (!dictionary.TryGetValue(stableIndex, out var value))
				{
					value = Time.time - attackInterval;
				}
				array2[j] = new CombatState
				{
					srcStableIndex = stableIndex,
					lastAttackTime = value
				};
				array3[j] = World.gat.ResolveHandle(source);
			}
			EnsureGroupBufferCapacity(group, group.Count);
			group.combatStatesBuffer.SetData(array2);
			group.sourcePhysBuffer.SetData(array3);
			group.uploadedCount = group.Count;
			group.needsRebuild = false;
		}

		private void EnsureGroupBufferCapacity(CombatTemplateGroup group, int requiredCount)
		{
			if (requiredCount > 0 && (group.combatStatesBuffer == null || group.sourcePhysBuffer == null || group.combatStatesBuffer.count < requiredCount || group.sourcePhysBuffer.count < requiredCount))
			{
				int minCapacity = Mathf.NextPowerOfTwo(Mathf.Max(16, requiredCount));
				int uploadedCount = group.uploadedCount;
				CombatState[] data = ((uploadedCount > 0) ? new CombatState[uploadedCount] : null);
				uint[] data2 = ((uploadedCount > 0) ? new uint[uploadedCount] : null);
				if (uploadedCount > 0)
				{
					group.combatStatesBuffer?.GetData(data);
					group.sourcePhysBuffer?.GetData(data2);
				}
				ComputeBuffer combatStatesBuffer = group.combatStatesBuffer;
				ComputeBuffer sourcePhysBuffer = group.sourcePhysBuffer;
				group.combatStatesBuffer = _combatStatePool.Rent(minCapacity);
				group.sourcePhysBuffer = _sourcePhysicalPool.Rent(minCapacity);
				if (uploadedCount > 0)
				{
					group.combatStatesBuffer.SetData(data, 0, 0, uploadedCount);
					group.sourcePhysBuffer.SetData(data2, 0, 0, uploadedCount);
				}
				RetirePooledBuffer(_combatStatePool, combatStatesBuffer);
				RetirePooledBuffer(_sourcePhysicalPool, sourcePhysBuffer);
			}
		}

		private void EnsureCombatEventBufferCapacity(int requiredCount)
		{
			if (requiredCount <= 0)
			{
				return;
			}
			if (_combatEventAppendBuffer != null && _combatEventAppendBuffer.count >= requiredCount)
			{
				if (_combatEventCountBuffer == null)
				{
					_combatEventCountBuffer = _combatEventCountPool.Rent(1);
				}
				return;
			}
			int minCapacity = Mathf.NextPowerOfTwo(Mathf.Max(16, requiredCount));
			ComputeBuffer combatEventAppendBuffer = _combatEventAppendBuffer;
			_combatEventAppendBuffer = _combatEventPool.Rent(minCapacity);
			if (_combatEventCountBuffer == null)
			{
				_combatEventCountBuffer = _combatEventCountPool.Rent(1);
			}
			RetirePooledBuffer(_combatEventPool, combatEventAppendBuffer);
		}

		private static void RetirePooledBuffer(ComputeBufferPool pool, ComputeBuffer buffer)
		{
			if (pool == null || buffer == null)
			{
				return;
			}
			Action retire = () =>
			{
				pool.Return(buffer);
			};
			if (World.bufferRelayoutUtil != null)
			{
				World.bufferRelayoutUtil.ScheduleAfterGpu(retire);
				return;
			}
			AsyncGPUReadback.Request(buffer, (AsyncGPUReadbackRequest _) =>
			{
				retire();
			});
		}

		private void ReleaseGroupBuffers(CombatTemplateGroup group)
		{
			if (group != null)
			{
				RetirePooledBuffer(_combatStatePool, group.combatStatesBuffer);
				RetirePooledBuffer(_sourcePhysicalPool, group.sourcePhysBuffer);
				group.combatStatesBuffer = null;
				group.sourcePhysBuffer = null;
				group.uploadedCount = 0;
				group.needsRebuild = false;
			}
		}

		protected void ReleaseBuffers()
		{
			for (int i = 0; i < _combatTemplateGroups.Count; i++)
			{
				ReleaseGroupBuffers(_combatTemplateGroups[i]);
			}
			RetirePooledBuffer(_combatEventPool, _combatEventAppendBuffer);
			RetirePooledBuffer(_combatEventCountPool, _combatEventCountBuffer);
			_combatEventAppendBuffer = null;
			_combatEventCountBuffer = null;
			_readbackPending = false;
			_pendingReadbackGeneration = -1;
		}

		private void FlushPendingAttackAnimations()
		{
			if (World.gat == null || World.gatAnimationManager == null || _pendingAttackAnimation.Count == 0)
			{
				return;
			}
			List<Handle> list = new List<Handle>();
			List<Handle> list2 = new List<Handle>();
			for (int i = 0; i < _pendingAttackAnimation.Count; i++)
			{
				PendingAttackAnimation pendingAttackAnimation = _pendingAttackAnimation[i];
				if (IsAttackingTarget(pendingAttackAnimation.source, pendingAttackAnimation.target))
				{
					_activeAttackAnimationTargets[pendingAttackAnimation.source] = pendingAttackAnimation.target;
					if (pendingAttackAnimation.animationType == AnimationEnum.ATTACK)
					{
						list.Add(pendingAttackAnimation.source);
					}
					else if (pendingAttackAnimation.animationType == AnimationEnum.EAT)
					{
						list2.Add(pendingAttackAnimation.source);
					}
				}
			}
			if (list.Count > 0)
			{
				World.gatAnimationManager.PlayAnimations(list.ToArray(), AnimationEnum.ATTACK, 0, filterOnlyWhenIdling: true);
			}
			if (list2.Count > 0)
			{
				World.gatAnimationManager.PlayAnimations(list2.ToArray(), AnimationEnum.EAT, 0, filterOnlyWhenIdling: true);
			}
		}

		private void InvalidateAttackEvents(Handle source)
		{
			_pendingAttackAnimation.RemoveAll((PendingAttackAnimation a) => a.source == source);
			_activeAttackAnimationTargets.Remove(source);
		}

		private void DispatchCombat()
		{
			ComputeBuffer instanceMatricesBuffer = World.gat.GetInstanceMatricesBuffer();
			ComputeBuffer instanceInfoBuffer = World.gat.GetInstanceInfoBuffer();
			ComputeBuffer computeBuffer = World.gatAnimationManager?.GetSubAnimationInfosBuffer();
			ComputeBuffer computeBuffer2 = World.gatAnimationManager?.GetAnimationInfosBuffer();
			if (instanceMatricesBuffer == null || instanceInfoBuffer == null || computeBuffer == null || computeBuffer2 == null || _combatEventAppendBuffer == null || _combatEventCountBuffer == null)
			{
				return;
			}
			_combatEventAppendBuffer.SetCounterValue(0u);
			combatShader.SetBuffer(_combatKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			combatShader.SetBuffer(_combatKernel, Constants.gatInstanceInfoID, instanceInfoBuffer);
			combatShader.SetBuffer(_combatKernel, Constants.gatSubAnimationInfosID, computeBuffer);
			combatShader.SetBuffer(_combatKernel, Constants.gatAnimationInfosID, computeBuffer2);
			combatShader.SetFloat(Constants.smallRepulsionRangeID, World.gat.SmallRepulsionRange);
			combatShader.SetFloat(Constants.bigRepulsionRangeID, World.gat.BigRepulsionRange);
			combatShader.SetInt(Constants.largeObjectPhysIndexID, World.gat.largeObjectPhysIndex);
			combatShader.SetFloat(Constants.combatYHeightID, combatYHeight);
			combatShader.SetFloat(Constants.attackIntervalID, attackInterval);
			combatShader.SetFloat(Constants.currentTimeID, Time.time);
			BindExtraShaderData();
			bool flag = false;
			for (int i = 0; i < _combatTemplateGroups.Count; i++)
			{
				CombatTemplateGroup combatTemplateGroup = _combatTemplateGroups[i];
				Template template = World.gat.GetTemplate(combatTemplateGroup.templateIndex);
				if (!(template == null) && combatTemplateGroup.Count > 0 && combatTemplateGroup.combatStatesBuffer != null && combatTemplateGroup.sourcePhysBuffer != null)
				{
					combatShader.SetBuffer(_combatKernel, CombatStatesBufferID, combatTemplateGroup.combatStatesBuffer);
					combatShader.SetBuffer(_combatKernel, Constants.sourcePhysicalIndicesID, combatTemplateGroup.sourcePhysBuffer);
					combatShader.SetBuffer(_combatKernel, Constants.combatEventAppendID, _combatEventAppendBuffer);
					combatShader.SetInt(Constants.agentCountID, combatTemplateGroup.Count);
					combatShader.SetInt(Constants.combatAgentOffsetID, 0);
					combatShader.SetInt(Constants.idleAnimationCountID, template.idleAnimationCount);
					combatShader.SetFloat(Constants.maxFoeDistanceSqID, template.maxCommandDistance * template.maxCommandDistance);
					combatShader.Dispatch(_combatKernel, (combatTemplateGroup.Count + 63) / 64, 1, 1);
					flag = true;
				}
			}
			if (!flag)
			{
				return;
			}
			ComputeBuffer.CopyCount(_combatEventAppendBuffer, _combatEventCountBuffer, 0);
			_readbackPending = true;
			int readbackGeneration = ++_readbackGeneration;
			int combatStateVersion = _combatStateVersion;
			_pendingReadbackGeneration = readbackGeneration;
			ComputeBuffer eventBuffer = _combatEventAppendBuffer;
			ComputeBuffer eventCountBuffer = _combatEventCountBuffer;
			AsyncGPUReadback.Request(eventCountBuffer, (AsyncGPUReadbackRequest countReq) =>
			{
				if (!IsCurrentReadback(readbackGeneration, combatStateVersion, eventBuffer, eventCountBuffer))
				{
					CompleteReadback(readbackGeneration);
				}
				else if (countReq.hasError || World.isShuttingDown)
				{
					CompleteReadback(readbackGeneration);
				}
				else
				{
					int eventCount = (int)countReq.GetData<uint>()[0];
					if (eventCount <= 0)
					{
						CompleteReadback(readbackGeneration);
					}
					else
					{
						AsyncGPUReadback.Request(eventBuffer, (AsyncGPUReadbackRequest dataReq) =>
						{
							if (IsCurrentReadback(readbackGeneration, combatStateVersion, eventBuffer, eventCountBuffer) && !dataReq.hasError && !World.isShuttingDown)
							{
								ProcessCombatEvents(dataReq, eventCount);
							}
							CompleteReadback(readbackGeneration);
						});
					}
				}
			});
		}

		private bool IsCurrentReadback(int readbackGeneration, int combatStateVersion, ComputeBuffer eventBuffer, ComputeBuffer eventCountBuffer)
		{
			if (_readbackPending && _pendingReadbackGeneration == readbackGeneration && _combatStateVersion == combatStateVersion && _combatEventAppendBuffer == eventBuffer)
			{
				return _combatEventCountBuffer == eventCountBuffer;
			}
			return false;
		}

		private void CompleteReadback(int readbackGeneration)
		{
			if (_pendingReadbackGeneration == readbackGeneration)
			{
				_pendingReadbackGeneration = -1;
				_readbackPending = false;
			}
		}

		private void ProcessCombatEvents(AsyncGPUReadbackRequest dataRequest, int eventCount)
		{
			if (World.gat == null)
			{
				return;
			}
			NativeArray<CombatEventGPU> data = dataRequest.GetData<CombatEventGPU>();
			int num = Mathf.Min(eventCount, data.Length);
			Dictionary<AttackSession, List<Handle>> dictionary = null;
			for (int i = 0; i < num; i++)
			{
				CombatEventGPU combatEventGPU = data[i];
				if (combatEventGPU.eventType == CombatEventType.RemoveTarget && TryGetSourceSession(combatEventGPU.sourceHandle, out var session) && (combatEventGPU.targetHandle.isNull || !(session.TargetHandle != combatEventGPU.targetHandle)))
				{
					if (dictionary == null)
					{
						dictionary = new Dictionary<AttackSession, List<Handle>>();
					}
					if (!dictionary.TryGetValue(session, out var value))
					{
						value = new List<Handle>();
						dictionary.Add(session, value);
					}
					value.Add(combatEventGPU.sourceHandle);
				}
			}
			if (dictionary != null)
			{
				foreach (KeyValuePair<AttackSession, List<Handle>> item in dictionary)
				{
					DetachSourcesFromSession(item.Key, item.Value, removeFromBehavior: true);
					if (item.Key.AgentCount == 0)
					{
						CompleteAttackSession(item.Key);
					}
				}
			}
			for (int j = 0; j < num; j++)
			{
				CombatEventGPU combatEventGPU2 = data[j];
				Handle sourceHandle = combatEventGPU2.sourceHandle;
				Handle targetHandle = combatEventGPU2.targetHandle;
				switch (combatEventGPU2.eventType)
				{
				case CombatEventType.Attack:
					if (IsAttackingTarget(sourceHandle, targetHandle))
					{
						AnimationEnum animationType = (((int)combatEventGPU2.targetFaction <= 3) ? AnimationEnum.EAT : AnimationEnum.ATTACK);
						_pendingAttackAnimation.Add(new PendingAttackAnimation
						{
							source = sourceHandle,
							target = targetHandle,
							animationType = animationType
						});
					}
					break;
				case CombatEventType.CantReachAbove:
					if (IsAttackingTarget(sourceHandle, targetHandle) && UnityEngine.Random.value > 0.5f)
					{
						GATAnimationManager gatAnimationManager = World.gatAnimationManager;
						Handle[] handles = new Handle[1] { sourceHandle };
						int? motionSetFilterMatch = 0;
						Template templateFromHandle = World.gat.GetTemplateFromHandle(sourceHandle);
						gatAnimationManager.PlayAnimations(handles, AnimationEnum.WANT, motionSetFilterMatch, filterOnlyWhenIdling: true, null, templateFromHandle);
						int gatPhysicalIndex = World.gat.ResolveHandle(sourceHandle);
						World.speechManager.PlaySpeech(combatEventGPU2.srcHeadPos, AudioGroupEnum.IDLE, gatPhysicalIndex);
					}
					break;
				}
			}
		}
	}
}
