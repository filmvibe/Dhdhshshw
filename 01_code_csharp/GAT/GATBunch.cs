using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public class GATBunch : IDisposable
	{
		internal struct ConstraintData
		{
			public int indexA;

			public int indexB;

			public float radius;
		}

		internal struct ConstraintPair
		{
			public Handle handleA;

			public Handle handleB;

			public float radius;
		}

		internal readonly List<ConstraintPair> Pairs = new List<ConstraintPair>();

		internal bool Dirty = true;

		internal int pairsToUseForAvgRadianOffset = -1;

		private bool _disposed;

		private bool _interrupted;

		private float _startedAtTime = -1f;

		private float _breakStartupIgnoreTime;

		internal Handle[] OrderedMembers { get; private set; }

		internal int ColumnCount { get; private set; }

		public event Action<Vector3, Vector3> onBunchAveragesReceived;

		public event Action onBreak;

		internal event Action<GATBunch> OnDisposed;

		public GATBunch(float breakStartupIgnoreTime)
		{
			_startedAtTime = Time.time;
			_breakStartupIgnoreTime = breakStartupIgnoreTime;
		}

		public void AddPair(Handle a, Handle b, float radius)
		{
			if (!_disposed)
			{
				Pairs.Add(new ConstraintPair
				{
					handleA = a,
					handleB = b,
					radius = radius
				});
				Dirty = true;
			}
		}

		internal void SetOrderedMembers(Handle[] members, int columnCount)
		{
			if (!_disposed)
			{
				OrderedMembers = ((members != null) ? ((Handle[])members.Clone()) : null);
				ColumnCount = Mathf.Max(1, columnCount);
				Dirty = true;
			}
		}

		public void Dispose()
		{
			if (!_disposed)
			{
				_disposed = true;
				OnDisposed?.Invoke(this);
				OnDisposed = null;
				onBunchAveragesReceived = null;
				onBreak = null;
			}
		}

		internal void FireAverages(Vector3 averagePosition, Vector3 averageDirection)
		{
			onBunchAveragesReceived?.Invoke(averagePosition, averageDirection);
		}

		internal void FireOnBreak()
		{
			if (!_disposed && !_interrupted && !(Time.time - _startedAtTime < _breakStartupIgnoreTime))
			{
				_interrupted = true;
				onBreak?.Invoke();
			}
		}
	}
}
