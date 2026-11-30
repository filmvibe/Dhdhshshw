using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public sealed class ConstructionScheduler
	{
		private sealed class ConstructionJob
		{
			public BuildPlanManager.BuildPlan buildPlan;

			public readonly List<RigidTransform> materials = new List<RigidTransform>();

			public readonly HashSet<RigidTransform> delivered = new HashSet<RigidTransform>();

			public PickupJobHandle handle;
		}

		public const int GoalRadius = 4;

		private readonly PickupWorkerScheduler _pickup;

		private readonly Camera _camera;

		private readonly AudioGroup _commandConstructionAudio;

		private readonly float _commandReachDistance;

		private readonly float _maxDistanceFromSourceCommand;

		private readonly List<BuildPlanManager.BuildPlan> _nearbyBuildPlans = new List<BuildPlanManager.BuildPlan>();

		private readonly List<RigidTransform> _candidateScratch = new List<RigidTransform>();

		private readonly List<RigidTransform> _materialScratch = new List<RigidTransform>();

		private readonly List<RigidTransform> _availabilityCandidateScratch = new List<RigidTransform>();

		private readonly List<RigidTransform> _availabilityMaterialScratch = new List<RigidTransform>();

		private readonly List<RigidTransform> _claimMaterialScratch = new List<RigidTransform>();

		private readonly List<PickupJobHandle> _claimHandleScratch = new List<PickupJobHandle>();

		private readonly List<ConstructionJob> _jobs = new List<ConstructionJob>();

		private Vector3? _sourcePosition;

		public FollowController Follow { get; set; }

		public Vector3? SourceHudPosition => _sourcePosition;

		public ConstructionScheduler(PickupWorkerScheduler pickup, Camera camera, AudioGroup commandConstructionAudio, float commandReachDistance, float maxDistanceFromSourceCommand)
		{
			_pickup = pickup;
			_camera = camera;
			_commandConstructionAudio = commandConstructionAudio;
			_commandReachDistance = commandReachDistance;
			_maxDistanceFromSourceCommand = maxDistanceFromSourceCommand;
		}

		public bool TryStartConstructionCommand()
		{
			if (_camera == null || World.buildPlanManager == null || !World.buildPlanManager.GetBuildPlan(_camera.transform.position, _camera.transform.forward, _commandReachDistance, out var buildPlan))
			{
				return false;
			}
			_sourcePosition = buildPlan.gridPosition;
			World.buildPlanManager.GetBuildPlansInSphere(_sourcePosition.Value, _maxDistanceFromSourceCommand, _nearbyBuildPlans);
			_nearbyBuildPlans.Remove(buildPlan);
			_nearbyBuildPlans.Insert(0, buildPlan);
			CollectConstructionCandidates(_candidateScratch);
			int availableAgentCount = _pickup.AvailableWorkerCount;
			bool flag = false;
			for (int i = 0; i < _nearbyBuildPlans.Count; i++)
			{
				BuildPlanManager.BuildPlan buildPlan2 = _nearbyBuildPlans[i];
				if (IsPlanScheduled(buildPlan2) || !World.buildPlanManager.TryGetConstructionMaterials(buildPlan2, _candidateScratch, _materialScratch))
				{
					continue;
				}
				if (_materialScratch.Count == 0)
				{
					flag |= World.buildPlanManager.TryConstructBuildPlan(buildPlan2, _materialScratch, _camera.transform.position);
				}
				else
				{
					if (!_pickup.CanAssignCompleteJob(_materialScratch, ref availableAgentCount))
					{
						continue;
					}
					ConstructionJob constructionJob = new ConstructionJob
					{
						buildPlan = buildPlan2
					};
					constructionJob.materials.AddRange(_materialScratch);
					constructionJob.handle = CreateJobHandle(constructionJob);
					_jobs.Add(constructionJob);
					if (!StartJob(constructionJob) || !_jobs.Contains(constructionJob))
					{
						_jobs.Remove(constructionJob);
						_pickup.CancelWorkersForJob(constructionJob.handle, GATGoToAndAct.FailReason.Interrupted);
						availableAgentCount = _pickup.AvailableWorkerCount;
						continue;
					}
					for (int j = 0; j < constructionJob.materials.Count; j++)
					{
						_candidateScratch.Remove(constructionJob.materials[j]);
					}
					flag = true;
				}
			}
			if (!flag)
			{
				if (_jobs.Count == 0)
				{
					_sourcePosition = null;
				}
				return false;
			}
			CommandAudio.Play(_commandConstructionAudio);
			return true;
		}

		public bool CanStartConstructionCommand(BuildPlanManager.BuildPlan buildPlan)
		{
			if (buildPlan == null || World.buildPlanManager == null || !World.buildPlanManager.IsBuildPlanActive(buildPlan))
			{
				return false;
			}
			CollectConstructionCandidates(_availabilityCandidateScratch);
			if (!World.buildPlanManager.TryGetConstructionMaterials(buildPlan, _availabilityCandidateScratch, _availabilityMaterialScratch))
			{
				return false;
			}
			int availableAgentCount = _pickup.AvailableWorkerCount;
			return _pickup.CanAssignCompleteJob(_availabilityMaterialScratch, ref availableAgentCount);
		}

		private void CollectConstructionCandidates(List<RigidTransform> candidates)
		{
			candidates.Clear();
			foreach (RigidTransform selectedRigid in _pickup.SelectedRigids)
			{
				if (selectedRigid != null && !selectedRigid.IsCarried && selectedRigid.CommandShape != GATPickupBehavior.CommandShape.NONE && !candidates.Contains(selectedRigid))
				{
					candidates.Add(selectedRigid);
				}
			}
			_pickup.CollectUnassignedCarryingRigids(candidates);
		}

		private bool IsPlanScheduled(BuildPlanManager.BuildPlan buildPlan)
		{
			for (int i = 0; i < _jobs.Count; i++)
			{
				if (_jobs[i].buildPlan == buildPlan)
				{
					return true;
				}
			}
			return false;
		}

		private bool StartJob(ConstructionJob job)
		{
			_claimMaterialScratch.Clear();
			_claimHandleScratch.Clear();
			int num = 0;
			for (int i = 0; i < job.materials.Count; i++)
			{
				RigidTransform rigidTransform = job.materials[i];
				if (_pickup.TryAttachJobToActiveWorker(rigidTransform, job.handle))
				{
					num++;
					continue;
				}
				_claimMaterialScratch.Add(rigidTransform);
				_claimHandleScratch.Add(job.handle);
			}
			num += _pickup.TryClaimNewWorkersForJobs(_claimMaterialScratch, _claimHandleScratch);
			return num == job.materials.Count;
		}

		private PickupJobHandle CreateJobHandle(ConstructionJob job)
		{
			return new PickupJobHandle
			{
				CarryIcon = ScreenIcon.CONSTRUCTING,
				DropoffPosition = job.buildPlan.gridPosition,
				HudPosition = job.buildPlan.gridPosition,
				DropoffGoalRadius = 4,
				OutlineKind = CommandVisuals.PrimaryOutlineKind.Construction,
				OnDelivered = (RigidTransform rigid) =>
				{
					OnMaterialDelivered(job, rigid);
				},
				OnCancelled = (RigidTransform _, bool _) =>
				{
					OnMaterialCancelled(job);
				}
			};
		}

		private void OnMaterialDelivered(ConstructionJob job, RigidTransform rigid)
		{
			if (_jobs.Contains(job) && !(rigid == null) && job.delivered.Add(rigid) && job.delivered.Count == job.materials.Count)
			{
				_jobs.Remove(job);
				Vector3 soundPosition = ((_camera != null) ? _camera.transform.position : ((Vector3)job.buildPlan.gridPosition));
				World.buildPlanManager?.TryConstructBuildPlan(job.buildPlan, job.materials, soundPosition);
				FinishIfIdle();
			}
		}

		private void OnMaterialCancelled(ConstructionJob job)
		{
			if (_jobs.Remove(job))
			{
				_pickup.CancelWorkersForJob(job.handle, GATGoToAndAct.FailReason.Interrupted);
				FinishIfIdle();
			}
		}

		public void CancelForFollow()
		{
			for (int i = 0; i < _jobs.Count; i++)
			{
				_pickup.DetachJob(_jobs[i].handle);
			}
			_jobs.Clear();
			_sourcePosition = null;
		}

		public void ResumeAfterDeletedBuildPlan()
		{
			if (World.buildPlanManager == null)
			{
				return;
			}
			for (int num = _jobs.Count - 1; num >= 0; num--)
			{
				ConstructionJob constructionJob = _jobs[num];
				if (!World.buildPlanManager.IsBuildPlanActive(constructionJob.buildPlan))
				{
					_jobs.RemoveAt(num);
					_pickup.CancelWorkersForJob(constructionJob.handle, GATGoToAndAct.FailReason.Interrupted);
				}
			}
			FinishIfIdle();
		}

		private void FinishIfIdle()
		{
			if (_jobs.Count <= 0)
			{
				_sourcePosition = null;
				Follow?.ResumeFollowingIfIdle();
			}
		}

		public void ClearForWorldLoad()
		{
			CancelForFollow();
		}
	}
}
