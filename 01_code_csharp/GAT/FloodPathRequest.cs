using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace GAT
{
	public class FloodPathRequest : IDisposable
	{
		public enum State
		{
			COARSE_SEARCH = 0,
			FINE_SEARCH = 1,
			SUCCESS = 2,
			FAILURE = 3
		}

		public struct FlowFieldChanges
		{
			public Vector3Int? newEnd;

			public IReadOnlyList<InstanceDataExtraction> newTargets;

			public bool forceRestart;

			public bool HasAny
			{
				get
				{
					if (!newEnd.HasValue && (newTargets == null || newTargets.Count <= 0))
					{
						return forceRestart;
					}
					return true;
				}
			}
		}

		internal class ChunkSearch : ISortComparison
		{
			public readonly uint chunkCoordPacked;

			public readonly uint cost;

			public readonly uint floodGroup;

			public readonly uint floodGroupCellPacked;

			public readonly ChunkSearch parent;

			public readonly int heuristic;

			public int sortValue => heuristic;

			public ChunkSearch(uint c, uint cs, uint fg, ChunkSearch p, int h, uint fgc)
			{
				chunkCoordPacked = c;
				cost = cs;
				floodGroup = fg;
				parent = p;
				heuristic = h;
				floodGroupCellPacked = fgc;
			}
		}

		private readonly struct NextStep
		{
			public readonly uint nextPacked;

			public readonly Vector3Int stepDir;

			public readonly Side side;

			public NextStep(uint n, Vector3Int d, Side s)
			{
				nextPacked = n;
				stepDir = d;
				side = s;
			}
		}

		private const int MaxPackedFlowCost = 65535;

		private const float FlowCostScale = 65536f;

		internal readonly byte flowFieldId;

		private Action<FlowField> _onFlowFieldReady;

		private readonly HashSet<Handle> _assignedAgents = new HashSet<Handle>();

		private int _maxEndDropDownHeight;

		private bool hasAppliedEnd;

		internal NativeHashMap<uint, int> cellsVisited;

		internal readonly Dictionary<uint, int[]> chunksVisited = new Dictionary<uint, int[]>();

		internal readonly HashSet<uint> targetsPacked = new HashSet<uint>();

		internal Vector3Int goalCellCoord;

		internal int lastEndCost = 1;

		private readonly HashSet<uint> agentsThatReachedEnd = new HashSet<uint>();

		private FlowFieldChanges _pendingChanges;

		private Vector3Int? _queuedEnd;

		private bool _queuedForceRestart;

		private IReadOnlyList<InstanceDataExtraction> _queuedTargets;

		private IReadOnlyList<InstanceDataExtraction> _lastTargets;

		private bool _retriedEmptyTargetExtraction;

		private readonly Dictionary<uint, NavManager.ChunkTopologyVersion> _topologyDependencies = new Dictionary<uint, NavManager.ChunkTopologyVersion>();

		private int _lastValidatedTopologyEpoch = -1;

		private volatile bool _topologyDependenciesNeedValidation;

		public float lastTargetRefreshTime = float.NegativeInfinity;

		private NavManager _navManager;

		private Task _task;

		private CancellationTokenSource _cts;

		private float _refreshInterval;

		private readonly List<ChunkSearch> _chunkQueue = new List<ChunkSearch>();

		private int _failAfterChunkQueueCount;

		private uint _goalChunkCoordPacked;

		private uint _goalFloodGroup;

		private uint _goalCellCoordPacked;

		private readonly FastCellQueue _cellQueue = new FastCellQueue();

		private ChunkSearch _currentCoarseChunkSearch;

		private int _goalHeuristic;

		public NativeArray<int3> outputCells;

		public NativeArray<float3> outputFlows;

		public int outputCellsCount;

		public int outputFlowsCount;

		public State finalState;

		public readonly ConcurrentQueue<(NativeArray<int3> cells, int count, NativeArray<float3> flows)> pendingUploads = new ConcurrentQueue<(NativeArray<int3>, int, NativeArray<float3>)>();

		private readonly ConcurrentQueue<Handle> pendingReachedEndEvents = new ConcurrentQueue<Handle>();

		private readonly Stopwatch _asyncStopwatch = new Stopwatch();

		private double _lastIntermediateComputeElapsed;

		private bool _isDisposalFinalized;

		public int endRadius { get; private set; }

		public Vector3Int end { get; private set; }

		public uint? endFloodGroup { get; private set; }

		public State state { get; private set; }

		public bool isDisposed { get; private set; }

		public int? lastTargetCount { get; private set; }

		public bool atLeastOneBranchFinished => lastEndCost > 1;

		public bool allAgentsFinished
		{
			get
			{
				if (lowestUsedValidPathCost > -endRadius)
				{
					return state == State.SUCCESS;
				}
				return false;
			}
		}

		public bool HasPendingEnd => _pendingChanges.newEnd.HasValue;

		public bool HasPendingChanges
		{
			get
			{
				if (!_pendingChanges.HasAny && !_queuedEnd.HasValue && !_queuedForceRestart)
				{
					if (_queuedTargets != null)
					{
						return _queuedTargets.Count > 0;
					}
					return false;
				}
				return true;
			}
		}

		public bool IsTaskRunning
		{
			get
			{
				if (_task != null)
				{
					return !_task.IsCompleted;
				}
				return false;
			}
		}

		internal Task TaskHandle => _task;

		public int lowestUsedValidPathCost { get; private set; } = int.MinValue;

		internal bool HasAssignedAgents => _assignedAgents.Count > 0;

		internal bool HasTargets
		{
			get
			{
				if (_lastTargets != null)
				{
					return _lastTargets.Count > 0;
				}
				return false;
			}
		}

		public event Action<Handle> OnAgentReachedEnd;

		internal FloodPathRequest(NavManager navManager, byte flowFieldId, int endRadius, int maxEndDropDownHeight, Action<FlowField> onReady)
		{
			_navManager = navManager;
			this.flowFieldId = flowFieldId;
			this.endRadius = Mathf.Max(1, endRadius);
			_maxEndDropDownHeight = Mathf.Max(0, maxEndDropDownHeight);
			_onFlowFieldReady = onReady;
		}

		public void SetEndRadius(int radius)
		{
			endRadius = Mathf.Max(1, radius);
		}

		public void AssignAgents(Handle[] handles, FloodPathRequest previousRequest = null, Action onComplete = null)
		{
			if (previousRequest != null && previousRequest.TransferAgentsTo(this, handles, onComplete))
			{
				return;
			}
			if (isDisposed || handles == null || handles.Length == 0)
			{
				onComplete?.Invoke();
				return;
			}
			for (int i = 0; i < handles.Length; i++)
			{
				if (!handles[i].isNull)
				{
					_assignedAgents.Add(handles[i]);
				}
			}
			_navManager?.SetAgentsFlowFieldIndex(this, handles, flowFieldId, onComplete);
		}

		private bool TransferAgentsTo(FloodPathRequest destination, Handle[] handles, Action onComplete)
		{
			if (isDisposed || destination == null || destination.isDisposed || this == destination || (object)_navManager != destination._navManager || handles == null || handles.Length == 0)
			{
				return false;
			}
			for (int i = 0; i < handles.Length; i++)
			{
				if (!handles[i].isNull && !_assignedAgents.Contains(handles[i]))
				{
					return false;
				}
			}
			for (int j = 0; j < handles.Length; j++)
			{
				Handle item = handles[j];
				_assignedAgents.Remove(item);
				if (!item.isNull)
				{
					destination._assignedAgents.Add(item);
				}
			}
			destination._navManager?.SetAgentsFlowFieldIndex(destination, handles, destination.flowFieldId, onComplete);
			if (_assignedAgents.Count == 0)
			{
				Dispose();
			}
			return true;
		}

		public void RemoveFromFlowField(Handle[] handles)
		{
			if (!isDisposed && handles != null && handles.Length != 0)
			{
				for (int i = 0; i < handles.Length; i++)
				{
					_assignedAgents.Remove(handles[i]);
				}
				World.gatUtilities?.SetInstancesFlowFieldIndexIfMatches(handles, flowFieldId, byte.MaxValue, null);
			}
		}

		public void RefreshTargets()
		{
			if (!isDisposed)
			{
				_navManager?.RefreshFlowFieldTargets(this);
			}
		}

		public void Dispose()
		{
			_navManager?.ReleaseFlowField(this);
		}

		internal void Invalidate()
		{
			if (!isDisposed)
			{
				isDisposed = true;
				_cts?.Cancel();
				if (_assignedAgents.Count != 0 && !(World.gatUtilities == null))
				{
					Handle[] array = new Handle[_assignedAgents.Count];
					_assignedAgents.CopyTo(array);
					_assignedAgents.Clear();
					World.gatUtilities.SetInstancesFlowFieldIndexIfMatches(array, flowFieldId, byte.MaxValue, null);
				}
			}
		}

		internal void NotifyFlowFieldReady(FlowField flowField)
		{
			_onFlowFieldReady?.Invoke(flowField);
		}

		internal void FinalizeDisposal()
		{
			if (!_isDisposalFinalized)
			{
				_isDisposalFinalized = true;
				ReleaseOutputs();
				if (cellsVisited.IsCreated)
				{
					cellsVisited.Dispose();
				}
				_cts?.Dispose();
				_cts = null;
				_task = null;
			}
		}

		internal void ReleaseOutputs()
		{
			if (outputCells.IsCreated)
			{
				NavManager.CellsPool.Return(outputCells);
				outputCells = default;
			}
			if (outputFlows.IsCreated)
			{
				NavManager.FlowsPool.Return(outputFlows);
				outputFlows = default;
			}
			(NativeArray<int3>, int, NativeArray<float3>) result;
			while (pendingUploads.TryDequeue(out result))
			{
				if (result.Item1.IsCreated)
				{
					NavManager.CellsPool.Return(result.Item1);
				}
				if (result.Item3.IsCreated)
				{
					NavManager.FlowsPool.Return(result.Item3);
				}
			}
		}

		internal void DispatchAgentReachedEndEvents()
		{
			Handle result;
			while (pendingReachedEndEvents.TryDequeue(out result))
			{
				if (!result.isNull)
				{
					OnAgentReachedEnd?.Invoke(result);
				}
			}
		}

		public void SetEnd(Vector3Int newEnd)
		{
			if (!isDisposed)
			{
				_pendingChanges.newEnd = newEnd;
			}
		}

		public void SetTargets(IReadOnlyList<InstanceDataExtraction> targets)
		{
			if (!isDisposed && targets != null && targets.Count != 0)
			{
				_retriedEmptyTargetExtraction = false;
				_lastTargets = targets;
				_pendingChanges.newTargets = targets;
			}
		}

		internal bool ShouldRetryEmptyTargetExtraction()
		{
			if (_retriedEmptyTargetExtraction)
			{
				return false;
			}
			_retriedEmptyTargetExtraction = true;
			return true;
		}

		internal void RecordTopologyDependency(uint chunkCoordPacked, NavManager.ChunkTopologyVersion dependency)
		{
			if (_topologyDependencies.TryGetValue(chunkCoordPacked, out var value))
			{
				bool wasCurrent = value.wasCurrent && dependency.wasCurrent && value.Matches(dependency);
				dependency = new NavManager.ChunkTopologyVersion(dependency.geometryRevision, dependency.waterRevision, dependency.waterConfigurationRevision, wasCurrent);
			}
			_topologyDependencies[chunkCoordPacked] = dependency;
		}

		internal bool QueueForceRestartIfTopologyChanged()
		{
			if (IsTaskRunning || _navManager == null || _topologyDependencies.Count == 0)
			{
				return false;
			}
			int topologyEpoch = _navManager.TopologyEpoch;
			if (!_topologyDependenciesNeedValidation && _lastValidatedTopologyEpoch == topologyEpoch)
			{
				return false;
			}
			_topologyDependenciesNeedValidation = false;
			_lastValidatedTopologyEpoch = topologyEpoch;
			foreach (KeyValuePair<uint, NavManager.ChunkTopologyVersion> topologyDependency in _topologyDependencies)
			{
				if (!_navManager.IsTopologyDependencyCurrent(topologyDependency.Key, topologyDependency.Value))
				{
					_pendingChanges.forceRestart = true;
					return true;
				}
			}
			return false;
		}

		internal void ApplyPendingChanges()
		{
			if (_pendingChanges.forceRestart)
			{
				_queuedForceRestart = true;
				_pendingChanges.forceRestart = false;
				_queuedTargets = _lastTargets;
				if (hasAppliedEnd)
				{
					_queuedEnd = end;
				}
				state = State.COARSE_SEARCH;
			}
			if (_pendingChanges.newEnd.HasValue)
			{
				_queuedEnd = _pendingChanges.newEnd.Value;
				_pendingChanges.newEnd = null;
				state = State.COARSE_SEARCH;
			}
			if (_pendingChanges.newTargets != null)
			{
				_queuedTargets = _pendingChanges.newTargets;
				_pendingChanges.newTargets = null;
				if (state != State.FAILURE)
				{
					state = State.COARSE_SEARCH;
				}
			}
		}

		private void ApplyQueuedChangesForSearch()
		{
			if (_queuedForceRestart)
			{
				_queuedForceRestart = false;
				ResetSearchState();
			}
			if (_queuedEnd.HasValue)
			{
				Vector3Int vector3Int = FindNearestSlideableWalkable(ToInt3(_queuedEnd.Value), out var resultFloodGroup);
				_queuedEnd = null;
				if (!hasAppliedEnd || vector3Int != end || resultFloodGroup != endFloodGroup)
				{
					end = vector3Int;
					endFloodGroup = resultFloodGroup;
					hasAppliedEnd = true;
					ResetSearchState();
					state = State.COARSE_SEARCH;
				}
			}
			if (_queuedTargets != null)
			{
				IReadOnlyList<InstanceDataExtraction> queuedTargets = _queuedTargets;
				_queuedTargets = null;
				ApplyTargets(queuedTargets);
			}
		}

		private void ResetSearchState()
		{
			if (cellsVisited.IsCreated)
			{
				cellsVisited.Clear();
			}
			chunksVisited.Clear();
			targetsPacked.Clear();
			agentsThatReachedEnd.Clear();
			lowestUsedValidPathCost = int.MinValue;
			lastEndCost = 1;
		}

		private void ApplyTargets(IReadOnlyList<InstanceDataExtraction> targetPairs)
		{
			lastTargetCount = targetPairs.Count;
			if (state == State.FAILURE)
			{
				return;
			}
			int count = targetsPacked.Count;
			lowestUsedValidPathCost = 1;
			bool flag = false;
			foreach (InstanceDataExtraction targetPair in targetPairs)
			{
				uint stableIndex = targetPair.stableIndex;
				uint num = Cell.Pack(FindNearestSlideableWalkable(ToInt3(Cell.Unpack(targetPair.cellPacked)), out var _));
				if (cellsVisited.IsCreated && cellsVisited.TryGetValue(num, out var item))
				{
					if (item > 0)
					{
						targetsPacked.Add(num);
						flag = true;
						continue;
					}
					lowestUsedValidPathCost = Math.Min(lowestUsedValidPathCost, item);
					if (item > -endRadius && agentsThatReachedEnd.Add(stableIndex))
					{
						Handle item2 = new Handle
						{
							stableIndex = (ushort)stableIndex
						};
						if (!item2.isNull)
						{
							pendingReachedEndEvents.Enqueue(item2);
						}
					}
				}
				else
				{
					targetsPacked.Add(num);
					flag = true;
				}
			}
			lowestUsedValidPathCost = (flag ? int.MinValue : lowestUsedValidPathCost);
			if (targetsPacked.Count - count > 0)
			{
				state = State.COARSE_SEARCH;
			}
			if (lowestUsedValidPathCost == int.MinValue || lowestUsedValidPathCost == 0 || !cellsVisited.IsCreated)
			{
				return;
			}
			List<uint> list = new List<uint>();
			foreach (KVPair<uint, int> item3 in cellsVisited)
			{
				if (item3.Value < lowestUsedValidPathCost)
				{
					list.Add(item3.Key);
				}
			}
			foreach (uint item4 in list)
			{
				cellsVisited.Remove(item4);
			}
		}

		internal void StartTask(NavManager navManager, float refreshInterval)
		{
			_navManager = navManager;
			_refreshInterval = refreshInterval;
			if (HasPendingChanges)
			{
				ApplyPendingChanges();
			}
			if (!cellsVisited.IsCreated)
			{
				cellsVisited = new NativeHashMap<uint, int>(256, Allocator.Persistent);
			}
			int minCapacity = Mathf.Max(cellsVisited.Count, 256);
			outputCells = NavManager.CellsPool.Rent(minCapacity);
			outputFlows = NavManager.FlowsPool.Rent(minCapacity);
			outputCellsCount = 0;
			outputFlowsCount = 0;
			lastTargetCount = null;
			_asyncStopwatch.Restart();
			_lastIntermediateComputeElapsed = double.MinValue;
			_topologyDependencies.Clear();
			_topologyDependenciesNeedValidation = false;
			_cts?.Dispose();
			_cts = new CancellationTokenSource();
			CancellationToken token = _cts.Token;
			_task = Task.Run(() =>
			{
				Execute(token);
			});
		}

		internal void ClearTask()
		{
			_task = null;
			_cts?.Dispose();
			_cts = null;
		}

		internal void WaitForTaskCompletion()
		{
			try
			{
				_task?.Wait();
			}
			catch
			{
			}
		}

		private void Execute(CancellationToken cancellationToken)
		{
			try
			{
				ApplyQueuedChangesForSearch();
				if (targetsPacked.Count > 0)
				{
					InitializeCoarseSearch(GetClosestTarget());
					while (state == State.COARSE_SEARCH || state == State.FINE_SEARCH)
					{
						cancellationToken.ThrowIfCancellationRequested();
						if (state == State.COARSE_SEARCH)
						{
							CoarseSearch();
						}
						else
						{
							FineSearch();
						}
					}
				}
				else
				{
					state = State.SUCCESS;
				}
				finalState = state;
				outputCellsCount = 0;
				outputFlowsCount = 0;
				ComputeFlowField();
			}
			catch (OperationCanceledException)
			{
				finalState = State.FAILURE;
			}
			catch (Exception)
			{
				finalState = State.FAILURE;
			}
			finally
			{
				_topologyDependenciesNeedValidation = true;
			}
		}

		private static int Heuristic(Vector3Int a, Vector3Int b)
		{
			int num = a.x - b.x;
			int num2 = a.y - b.y;
			int num3 = a.z - b.z;
			return num * num + num2 * num2 + num3 * num3;
		}

		private Vector3Int FindNearestSlideableWalkable(int3 cell, out uint? resultFloodGroup)
		{
			Vector3Int cell2 = ToVector3Int(cell);
			cell2 = _navManager.DropDownToWalkable(cell2, 3);
			Vector3Int vector3Int = cell2;
			resultFloodGroup = null;
			if (_navManager == null || !Cell.IsCellCoordInBounds(vector3Int))
			{
				return cell2;
			}
			if (_navManager.IsWalkableSurface(vector3Int))
			{
				resultFloodGroup = _navManager.GetFloodGroup(vector3Int, this);
				return vector3Int;
			}
			if (World.heightfield == null || _navManager.IsWalkableNavPrevent(vector3Int) || !IsOnHeightfieldQuad(vector3Int))
			{
				return cell2;
			}
			HashSet<uint> hashSet = new HashSet<uint>();
			while (Cell.IsCellCoordInBounds(vector3Int) && hashSet.Add(Cell.Pack(vector3Int)))
			{
				if (_navManager.IsWalkableSurface(vector3Int))
				{
					resultFloodGroup = _navManager.GetFloodGroup(vector3Int, this);
					return vector3Int;
				}
				if (_navManager.IsWalkableNavPrevent(vector3Int) || !IsOnHeightfieldQuad(vector3Int) || !TryGetGreatestDeclineSide(vector3Int, out var side) || !_navManager.IsLateralSlideAllowed(vector3Int, side))
				{
					break;
				}
				Vector3Int vector3Int2 = vector3Int + Cell.allSides[(int)side];
				if (!Cell.IsCellCoordInBounds(vector3Int2))
				{
					break;
				}
				vector3Int2 = _navManager.DropDownToWalkable(vector3Int2, _maxEndDropDownHeight);
				UnityEngine.Debug.DrawLine(vector3Int + new Vector3(0.5f, 0.65f, 0.5f), vector3Int2 + new Vector3(0.5f, 0.5f, 0.5f), Color.cyan, 2f);
				vector3Int = vector3Int2;
			}
			return cell2;
		}

		private static int3 ToInt3(Vector3Int cell)
		{
			return new int3(cell.x, cell.y, cell.z);
		}

		private static Vector3Int ToVector3Int(int3 cell)
		{
			return new Vector3Int(cell.x, cell.y, cell.z);
		}

		private static bool IsOnHeightfieldQuad(Vector3Int cell)
		{
			World.heightfield.GetCellCornerHeights(cell.x, cell.z, out var hA, out var hB, out var hC, out var hD);
			float num = Mathf.Min(Mathf.Min(hA, hB), Mathf.Min(hC, hD));
			float num2 = Mathf.Max(Mathf.Max(hA, hB), Mathf.Max(hC, hD));
			if ((float)cell.y >= num - 0.51f)
			{
				return (float)cell.y <= num2;
			}
			return false;
		}

		private static bool TryGetGreatestDeclineSide(Vector3Int cell, out Side side)
		{
			World.heightfield.GetCellCornerHeights(cell.x, cell.z, out var hA, out var hB, out var hC, out var hD);
			float num = (hA + hC) * 0.5f;
			float num2 = num - (hD + hC) * 0.5f;
			float num3 = num - (hB + hC) * 0.5f;
			float num4 = num - (hA + hB) * 0.5f;
			float num5 = num - (hA + hD) * 0.5f;
			side = Side.FRONT;
			float num6 = num2;
			if (num3 > num6)
			{
				num6 = num3;
				side = Side.RIGHT;
			}
			if (num4 > num6)
			{
				num6 = num4;
				side = Side.BACK;
			}
			if (num5 > num6)
			{
				num6 = num5;
				side = Side.LEFT;
			}
			return num6 > 0f;
		}

		private Vector3Int GetClosestTarget()
		{
			Vector3Int result = Vector3Int.zero;
			int num = int.MaxValue;
			foreach (uint item in targetsPacked)
			{
				Vector3Int vector3Int = Cell.Unpack(item);
				int num2 = Heuristic(vector3Int, end);
				if (num2 < num)
				{
					num = num2;
					result = vector3Int;
				}
			}
			return result;
		}

		private void InitializeCoarseSearch(Vector3Int nextGoalCell)
		{
			state = State.COARSE_SEARCH;
			goalCellCoord = nextGoalCell;
			_goalCellCoordPacked = Cell.Pack(goalCellCoord);
			Vector3Int chunkCoord = Cell.GetChunkCoord(goalCellCoord);
			_goalChunkCoordPacked = Cell.Pack(chunkCoord);
			uint? floodGroup = _navManager.GetFloodGroup(goalCellCoord, this);
			if (!floodGroup.HasValue)
			{
				NextCoarseSearch();
				return;
			}
			_goalFloodGroup = floodGroup.Value;
			if (!endFloodGroup.HasValue)
			{
				UnityEngine.Debug.LogWarning($"[FloodPathRequest] End cell {end} has no flood group - failing.");
				state = State.FAILURE;
				return;
			}
			uint num = Cell.Pack(Cell.GetChunkCoord(end));
			_chunkQueue.Clear();
			chunksVisited.Clear();
			_goalHeuristic = int.MaxValue;
			_chunkQueue.Add(new ChunkSearch(num, 0u, endFloodGroup.Value, null, _goalHeuristic, Cell.Pack(end)));
			int num2 = Mathf.CeilToInt(Mathf.Sqrt(Heuristic(Cell.Unpack(num), chunkCoord)));
			_failAfterChunkQueueCount = 50 + num2 * 3;
		}

		private void InitializeFineSearch(ChunkSearch startCoarseChunkSearch)
		{
			if (cellsVisited.TryGetValue(_goalCellCoordPacked, out var item) && item <= 0)
			{
				NextCoarseSearch();
				return;
			}
			int num = int.MinValue;
			for (int i = 4; i < 6; i++)
			{
				int4 int5 = Cell.cellNeighbors[i];
				uint key = Cell.Pack(goalCellCoord + new Vector3Int(int5.x, int5.y, int5.z));
				if (cellsVisited.TryGetValue(key, out var item2) && item2 <= 0 && _navManager.IsTransitionAllowedAndBothWalkable(goalCellCoord, (Side)i) && item2 > num)
				{
					num = item2;
				}
			}
			if (num != int.MinValue)
			{
				OnCompleteFineSearch(_goalCellCoordPacked, lastEndCost, num - 2);
				return;
			}
			state = State.FINE_SEARCH;
			InitializeNewCurrentCoarseChunkSearch(startCoarseChunkSearch);
			_cellQueue.Clear();
			_goalHeuristic = int.MaxValue;
			_cellQueue.AddToFront(new uint2(_goalCellCoordPacked, (uint)lastEndCost));
			cellsVisited[_goalCellCoordPacked] = lastEndCost;
		}

		private void InitializeNewCurrentCoarseChunkSearch(ChunkSearch newCurrent)
		{
			_currentCoarseChunkSearch = newCurrent;
			if (_currentCoarseChunkSearch != null && cellsVisited.TryGetValue(_currentCoarseChunkSearch.floodGroupCellPacked, out var item) && item > 0)
			{
				cellsVisited.Remove(_currentCoarseChunkSearch.floodGroupCellPacked);
			}
		}

		private void CoarseSearch()
		{
			if (_chunkQueue.Count == 0)
			{
				UnityEngine.Debug.LogError($"[FloodPathRequest] CoarseSearch exhausted queue for goal chunk {Cell.Unpack(_goalChunkCoordPacked)} group {_goalFloodGroup}");
				state = State.FAILURE;
				return;
			}
			ChunkSearch chunkSearch = _chunkQueue[0];
			_chunkQueue.RemoveAt(0);
			if (chunkSearch.chunkCoordPacked == _goalChunkCoordPacked && chunkSearch.floodGroup == _goalFloodGroup)
			{
				InitializeFineSearch(chunkSearch);
				return;
			}
			Vector3Int vector3Int = Cell.Unpack(chunkSearch.chunkCoordPacked);
			uint num = chunkSearch.cost + 1;
			for (int i = 0; i < 6; i++)
			{
				List<NavManager.FlowFieldSearchResult> list = _navManager._ASYNC_ONLY_GetChunkTransitions(chunkSearch.chunkCoordPacked, chunkSearch.floodGroup, (Side)i, this);
				Vector3Int vector3Int2 = vector3Int + BuildPart.neighborDirections[i];
				if (!Cell.IsChunkCoordInBounds(vector3Int2))
				{
					continue;
				}
				uint num2 = Cell.Pack(vector3Int2);
				if (!chunksVisited.TryGetValue(num2, out var value))
				{
					value = new int[_navManager.GetNumberofFloodGroupsInChunk(num2, this)];
					for (int j = 0; j < value.Length; j++)
					{
						value[j] = -1;
					}
					chunksVisited[num2] = value;
				}
				foreach (NavManager.FlowFieldSearchResult item in list)
				{
					int flowFieldIndex = (int)item.flowFieldIndex;
					if (flowFieldIndex >= value.Length)
					{
						int num3 = value.Length;
						int num4 = Math.Max(flowFieldIndex + 1, (num3 == 0) ? 1 : (num3 * 2));
						Array.Resize(ref value, num4);
						for (int k = num3; k < num4; k++)
						{
							value[k] = -1;
						}
						chunksVisited[num2] = value;
					}
					if (value[flowFieldIndex] == -1)
					{
						value[flowFieldIndex] = (int)num;
						int num5 = Heuristic(goalCellCoord, Cell.Unpack(item.avgSideCoordPacked));
						int binaryInsertionIndex = ISortComparison.GetBinaryInsertionIndex(_chunkQueue, num5);
						_chunkQueue.Insert(binaryInsertionIndex, new ChunkSearch(num2, num, item.flowFieldIndex, chunkSearch, num5, item.avgSideCoordPacked));
						if (_chunkQueue.Count > _failAfterChunkQueueCount)
						{
							UnityEngine.Debug.LogWarning($"[FloodPathRequest] CoarseSearch queue exceeded fail threshold of {_failAfterChunkQueueCount}");
							state = State.FAILURE;
							return;
						}
					}
				}
			}
		}

		private void FineSearch()
		{
			if (_cellQueue.Count == 0)
			{
				NextCoarseSearch();
				return;
			}
			uint2 obj = _cellQueue.RemoveFromFront();
			uint x = obj.x;
			Vector3Int vector3Int = Cell.Unpack(x);
			int num = (int)(obj.y + 1);
			if (cellsVisited.TryGetValue(x, out var item) && item <= 0)
			{
				OnCompleteFineSearch(x, num, item);
				return;
			}
			cellsVisited[x] = num;
			if (x == _currentCoarseChunkSearch.floodGroupCellPacked)
			{
				ChunkSearch currentCoarseChunkSearch = _currentCoarseChunkSearch;
				InitializeNewCurrentCoarseChunkSearch(currentCoarseChunkSearch.parent);
				if (_currentCoarseChunkSearch != null)
				{
					Vector3Int vector3Int2 = Cell.Unpack(currentCoarseChunkSearch.floodGroupCellPacked);
					Side side = BuildPart.InvertSide(Cell.GetSideDirection(Cell.Unpack(_currentCoarseChunkSearch.chunkCoordPacked), Cell.Unpack(currentCoarseChunkSearch.chunkCoordPacked)).Value);
					uint x2 = Cell.Pack(vector3Int2 + Cell.allSides[(int)side]);
					_cellQueue.Clear();
					_cellQueue.AddToFront(new uint2(x2, (uint)num));
					_goalHeuristic = int.MaxValue;
				}
				else
				{
					OnCompleteFineSearch(Cell.Pack(end), num, 0);
				}
				return;
			}
			Vector3Int b = Cell.Unpack(_currentCoarseChunkSearch.floodGroupCellPacked);
			int num2 = 6;
			while (num2-- > 0)
			{
				Vector3Int vector3Int3 = vector3Int + BuildPart.neighborDirections[num2];
				if (Cell.Pack(Cell.GetChunkCoord(vector3Int3)) != _currentCoarseChunkSearch.chunkCoordPacked)
				{
					continue;
				}
				uint num3 = Cell.Pack(vector3Int3);
				if (!_cellQueue.Contains(num3) && (!cellsVisited.TryGetValue(num3, out var item2) || item2 <= lastEndCost) && _navManager.IsTransitionAllowedAndBothWalkable(vector3Int, (Side)num2))
				{
					int num4 = Heuristic(vector3Int3, b);
					if (num4 < _goalHeuristic)
					{
						_goalHeuristic = num4;
						_cellQueue.AddToFront(new uint2(num3, (uint)num));
					}
					else
					{
						_cellQueue.AddToBack(new uint2(num3, (uint)num));
					}
				}
			}
		}

		private void OnCompleteFineSearch(uint lastCellPacked, int endCost, int costOffset)
		{
			int num = endCost - lastEndCost;
			uint num2 = lastCellPacked;
			int num3 = endCost;
			for (int i = 0; i < num; i++)
			{
				for (int j = 0; j < 6; j++)
				{
					int4 int5 = Cell.cellNeighbors[j];
					uint num4 = num2 + (uint)int5.w;
					if (cellsVisited.TryGetValue(num4, out var item) && item == num3 - 1)
					{
						cellsVisited[num2] = costOffset - i;
						num3 = item;
						num2 = num4;
						break;
					}
				}
			}
			lastEndCost = endCost;
			cellsVisited[num2] = costOffset - num + 1;
			NextCoarseSearch();
		}

		private void NextCoarseSearch()
		{
			targetsPacked.Remove(_goalCellCoordPacked);
			if (targetsPacked.Count == 0)
			{
				state = State.SUCCESS;
				return;
			}
			TryEmitIntermediateFlowField();
			InitializeCoarseSearch(GetClosestTarget());
		}

		private void TryEmitIntermediateFlowField()
		{
			double totalSeconds = _asyncStopwatch.Elapsed.TotalSeconds;
			if (!(totalSeconds - _lastIntermediateComputeElapsed < (double)_refreshInterval))
			{
				_lastIntermediateComputeElapsed = totalSeconds;
				outputCellsCount = 0;
				outputFlowsCount = 0;
				ComputeFlowField();
				if (outputCellsCount != 0)
				{
					NativeArray<int3> item = outputCells;
					NativeArray<float3> item2 = outputFlows;
					int item3 = outputCellsCount;
					outputCells = NavManager.CellsPool.Rent(outputCellsCount);
					outputFlows = NavManager.FlowsPool.Rent(outputFlowsCount);
					outputCellsCount = 0;
					outputFlowsCount = 0;
					pendingUploads.Enqueue((item, item3, item2));
				}
			}
		}

		private void ComputeFlowField()
		{
			int count = cellsVisited.Count;
			if (outputCells.Length < count)
			{
				NavManager.CellsPool.Return(outputCells);
				NavManager.FlowsPool.Return(outputFlows);
				outputCells = NavManager.CellsPool.Rent(count);
				outputFlows = NavManager.FlowsPool.Rent(count);
			}
			List<NextStep> sameCostSteps = new List<NextStep>(Cell.cellNeighbors.Length);
			Vector3Int vector3Int = Vector3Int.zero;
			foreach (KVPair<uint, int> item in cellsVisited)
			{
				int value = item.Value;
				if (value > 0)
				{
					continue;
				}
				uint key = item.Key;
				Vector3Int vector3Int2 = Cell.Unpack(key);
				Vector3Int stepDir = Vector3Int.zero;
				if (value < 0)
				{
					if (!TryGetNextStep(key, value, sameCostSteps, out var nextPacked, out stepDir))
					{
						continue;
					}
					if (stepDir.x == 0 && stepDir.z == 0 && stepDir.y != 0)
					{
						uint packedCell = nextPacked;
						uint nextPacked2;
						Vector3Int stepDir2;
						for (int i = value + 1; TryGetNextStep(packedCell, i, sameCostSteps, out nextPacked2, out stepDir2); i++)
						{
							if (stepDir2.x != 0 || stepDir2.z != 0)
							{
								stepDir = new Vector3Int(stepDir2.x, stepDir.y, stepDir2.z);
								break;
							}
							packedCell = nextPacked2;
						}
					}
					if (stepDir == Vector3Int.zero)
					{
						continue;
					}
					stepDir.y = 0;
					if (stepDir != Vector3Int.zero)
					{
						vector3Int = stepDir;
					}
					else
					{
						stepDir = vector3Int;
					}
				}
				int num = Mathf.Clamp(-value, 0, 65535);
				if (value > -endRadius)
				{
					stepDir.y += 100;
				}
				float y = (float)stepDir.y + (float)num / 65536f;
				outputCells[outputCellsCount++] = new int3(vector3Int2.x, vector3Int2.y, vector3Int2.z);
				outputFlows[outputFlowsCount++] = new float3(stepDir.x, y, stepDir.z);
			}
			int num2 = outputCellsCount;
			if (num2 == 0)
			{
				return;
			}
			Dictionary<uint, float3> dictionary = new Dictionary<uint, float3>(num2);
			for (int j = 0; j < num2; j++)
			{
				float3 value2 = DecodeFlowDirection(outputFlows[j]);
				dictionary[Cell.Pack(new Vector3Int(outputCells[j].x, outputCells[j].y, outputCells[j].z))] = value2;
			}
			bool flag = false;
			for (int k = 0; k < num2; k++)
			{
				float3 x = DecodeFlowDirection(outputFlows[k]);
				int3 int5 = outputCells[k];
				Vector3Int vector3Int3 = new Vector3Int(int5.x, int5.y, int5.z);
				int3 int6 = int5 + new int3((int)math.round(x.x), (int)math.round(x.y), (int)math.round(x.z));
				uint key2 = Cell.Pack(new Vector3Int(int6.x, int6.y, int6.z));
				float3? float5 = null;
				if (x.y == 0f && dictionary.TryGetValue(key2, out var value3) && value3.y == 0f && math.dot(x, value3) <= 0f)
				{
					Vector3Int chunkTo = vector3Int3 + new Vector3Int((int)math.round(value3.x), (int)math.round(value3.y), (int)math.round(value3.z));
					Side? sideDirection = Cell.GetSideDirection(vector3Int3, chunkTo);
					if (sideDirection.HasValue && _navManager.IsTransitionAllowedAndBothWalkable(vector3Int3, sideDirection.Value))
					{
						float5 = value3;
					}
				}
				if (float5.HasValue)
				{
					if (flag && math.any(outputFlows[k] + float5.Value != float3.zero))
					{
						outputFlows[k] += float5.Value;
					}
					flag = true;
				}
				else
				{
					flag = false;
				}
			}
			for (int l = 0; l < num2; l++)
			{
				Vector3 vector = DecodeFlowDirection(outputFlows[l]);
				if (vector.x != 0f || vector.z != 0f)
				{
					int3 int7 = outputCells[l];
					Vector3 vector2 = new Vector3((float)int7.x + 0.5f, (float)int7.y + 0.5f, (float)int7.z + 0.5f);
					UnityEngine.Debug.DrawLine(end: vector2 + vector * 0.5f, start: vector2 + Vector3.up * 0.1f, color: Color.cyan, duration: 2f);
				}
			}
		}

		private static float3 DecodeFlowDirection(float3 encodedFlow)
		{
			if (encodedFlow.y > 50f)
			{
				encodedFlow.y -= 100f;
			}
			return new float3(encodedFlow.x, 0f, encodedFlow.z);
		}

		private bool TryGetNextStep(uint packedCell, int cost, List<NextStep> sameCostSteps, out uint nextPacked, out Vector3Int stepDir)
		{
			sameCostSteps.Clear();
			int num = cost;
			nextPacked = 0u;
			stepDir = Vector3Int.zero;
			for (int i = 0; i < Cell.cellNeighbors.Length; i++)
			{
				int4 int5 = Cell.cellNeighbors[i];
				uint num2 = (uint)(packedCell + int5.w);
				if (cellsVisited.TryGetValue(num2, out var item) && item <= 0 && item > num)
				{
					if (item == cost + 1)
					{
						sameCostSteps.Add(new NextStep(num2, new Vector3Int(int5.x, int5.y, int5.z), (Side)i));
					}
					else if (_navManager.IsTransitionAllowedAndBothWalkable(Cell.Unpack(packedCell), (Side)i))
					{
						sameCostSteps.Clear();
						num = item;
						nextPacked = num2;
						stepDir = new Vector3Int(int5.x, int5.y, int5.z);
					}
				}
			}
			if (sameCostSteps.Count == 1)
			{
				nextPacked = sameCostSteps[0].nextPacked;
				stepDir = sameCostSteps[0].stepDir;
			}
			else if (sameCostSteps.Count > 1)
			{
				foreach (NextStep sameCostStep in sameCostSteps)
				{
					if (_navManager.IsTransitionAllowedAndBothWalkable(Cell.Unpack(packedCell), sameCostStep.side))
					{
						nextPacked = sameCostStep.nextPacked;
						stepDir = sameCostStep.stepDir;
						break;
					}
				}
			}
			return nextPacked != 0;
		}
	}
}
