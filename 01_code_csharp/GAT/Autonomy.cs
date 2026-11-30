using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public class Autonomy : MonoBehaviour
	{
		[Serializable]
		public class AnimationEventAudioGroup
		{
			public string eventName;

			public AudioGroup audioGroup;
		}

		[SerializeField]
		private GATCombatBaseBehavior combatBehavior;

		[SerializeField]
		private Template[] templates = Array.Empty<Template>();

		[SerializeField]
		private Template[] templatesItShouldAttackIfHungry;

		[SerializeField]
		private Template[] templatesItShouldAttackIfNotHungry;

		[SerializeField]
		private Template[] templatesItShouldEatIfHungry;

		[SerializeField]
		private Template[] templatesItShouldFleeFrom;

		[SerializeField]
		private Template[] templatesItShouldHuddleTo;

		[SerializeField]
		private AudioGroup eatAudioGroup;

		[SerializeField]
		private AnimationEventAudioGroup[] animationEventAudioGroups = Array.Empty<AnimationEventAudioGroup>();

		[SerializeField]
		private float alertRadius = 10f;

		[SerializeField]
		private int alertMotionSetFilter;

		[SerializeField]
		[Min(0f)]
		private float minFleeHuddleInterval = 5f;

		[SerializeField]
		[Min(0f)]
		private float fleeTime = 2f;

		[SerializeField]
		[Min(0f)]
		private float huddleTime = 1f;

		[SerializeField]
		[Range(0f, 1f)]
		private float fleeSoundChance = 0.5f;

		private GATTemplateRanges _cachedSelfTemplateRange;

		private GATTemplateRanges _cachedTemplatesToAttackIfHungry;

		private GATTemplateRanges _cachedTemplatesToAttackIfNotHungry;

		private GATTemplateRanges _cachedTemplatesToEatIfHungry;

		private GATTemplateRanges _cachedTemplatesToFleeFrom;

		private GATTemplateRanges _cachedTemplatesToHuddleTo;

		private bool _autonomousSightBehaviorsEnabled = true;

		private float _nextAlertTime;

		private readonly Dictionary<Handle, float> _nextFleeHuddleTimes = new Dictionary<Handle, float>();

		private readonly Dictionary<ushort, AudioGroup> _animationEventAudioGroupsById = new Dictionary<ushort, AudioGroup>();

		public GATTemplateRanges TemplatesToAttackIfHungry => _cachedTemplatesToAttackIfHungry;

		public GATTemplateRanges TemplatesToEatIfHungry => _cachedTemplatesToEatIfHungry;

		public GATTemplateRanges TemplateRange
		{
			get
			{
				if (_cachedSelfTemplateRange.entries == null)
				{
					if (!(World.gat != null))
					{
						return default;
					}
					return World.gat.GetTemplateRanges(templates);
				}
				return _cachedSelfTemplateRange;
			}
		}

		public void SetEnableAutonomousSightBehaviors(bool enable)
		{
			_autonomousSightBehaviorsEnabled = enable;
			if (!enable)
			{
				StopAutonomousAttacks();
			}
		}

		public void StopAutonomousAttacks()
		{
			combatBehavior?.StopAttackSessions(CommandOwnershipKind.AutonomousAttack);
		}

		public bool IsInTemplate(Handle handle)
		{
			if (World.gat == null || !World.gat.IsHandleValid(handle))
			{
				return false;
			}
			return _cachedSelfTemplateRange.IsWithinRange(World.gat.ResolveHandle(handle));
		}

		private void OnEnable()
		{
			_autonomousSightBehaviorsEnabled = true;
			_nextAlertTime = 0f;
			if (World.gat != null)
			{
				World.gat.OnTemplateEntriesLayoutChanged += RefreshCachedRanges;
				World.gat.onHandleDeleted += OnHandleDeleted;
			}
			if (World.gatSightBehavior != null)
			{
				World.gatSightBehavior.onSightChange += OnGATSightChange;
			}
			if ((bool)World.gatAnimationManager)
			{
				World.gatAnimationManager.AddEventListener("attack", OnAttackEvent);
				World.gatAnimationManager.AddEventListener("consume", OnConsumeEvent);
				SubscribeAnimationEventAudioGroups();
			}
			RefreshCachedRanges();
		}

		private void OnDisable()
		{
			SetEnableAutonomousSightBehaviors(enable: false);
			if (World.gat != null)
			{
				World.gat.OnTemplateEntriesLayoutChanged -= RefreshCachedRanges;
				World.gat.onHandleDeleted -= OnHandleDeleted;
			}
			if (World.gatSightBehavior != null)
			{
				World.gatSightBehavior.onSightChange -= OnGATSightChange;
			}
			if ((bool)World.gatAnimationManager)
			{
				World.gatAnimationManager.RemoveEventListener("attack", OnAttackEvent);
				World.gatAnimationManager.RemoveEventListener("consume", OnConsumeEvent);
				UnsubscribeAnimationEventAudioGroups();
			}
		}

		private void SubscribeAnimationEventAudioGroups()
		{
			_animationEventAudioGroupsById.Clear();
			HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
			for (int i = 0; i < animationEventAudioGroups.Length; i++)
			{
				AnimationEventAudioGroup animationEventAudioGroup = animationEventAudioGroups[i];
				if (animationEventAudioGroup != null && !string.IsNullOrEmpty(animationEventAudioGroup.eventName) && !(animationEventAudioGroup.audioGroup == null))
				{
					ushort animationEventId = GATAnimationManager.GetAnimationEventId(animationEventAudioGroup.eventName);
					if (animationEventId != 0 && hashSet.Add(animationEventAudioGroup.eventName))
					{
						_animationEventAudioGroupsById[animationEventId] = animationEventAudioGroup.audioGroup;
						World.gatAnimationManager.AddEventListener(animationEventAudioGroup.eventName, OnAnimationEventAudioGroup);
					}
				}
			}
		}

		private void UnsubscribeAnimationEventAudioGroups()
		{
			HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
			for (int i = 0; i < animationEventAudioGroups.Length; i++)
			{
				AnimationEventAudioGroup animationEventAudioGroup = animationEventAudioGroups[i];
				if (animationEventAudioGroup != null && !string.IsNullOrEmpty(animationEventAudioGroup.eventName) && hashSet.Add(animationEventAudioGroup.eventName))
				{
					World.gatAnimationManager.RemoveEventListener(animationEventAudioGroup.eventName, OnAnimationEventAudioGroup);
				}
			}
			_animationEventAudioGroupsById.Clear();
		}

		private void OnAnimationEventAudioGroup(TriggeredAnimationEventGPU animationEvent)
		{
			if (_animationEventAudioGroupsById.TryGetValue(animationEvent.EventIndex, out var value))
			{
				World.soundManager?.PlayGATSingle(animationEvent.instancePosition, value);
			}
		}

		private void OnConsumeEvent(TriggeredAnimationEventGPU _event)
		{
			if (!IsInTemplate(_event.SourceStableHandle) || combatBehavior == null)
			{
				return;
			}
			bool flag = !combatBehavior.IsAttackEventValid(_event.SourceStableHandle, _event.LookTargetStableHandle);
			if (!flag)
			{
				flag = ((World.gat != null) ? World.gat.ResolveHandle(_event.LookTargetStableHandle) : ushort.MaxValue) == ushort.MaxValue;
				if (!flag)
				{
					World.gat.DeleteInstance(_event.LookTargetStableHandle);
					World.gatUtilities.ApplyHungerDelta(_event.SourceStableHandle, -1, null);
					World.soundManager.PlayAudioGroup(_event.instancePosition, eatAudioGroup);
					World.speechManager.PlaySpeech(_event.instancePosition, AudioGroupEnum.NOM, World.gat.ResolveHandle(_event.SourceStableHandle));
				}
			}
			if (flag)
			{
				World.gatAnimationManager?.CompleteAnimations(new Handle[1] { _event.SourceStableHandle }, AnimationEnum.EAT, World.gat?.GetTemplateFromHandle(_event.SourceStableHandle));
			}
		}

		private void OnAttackEvent(TriggeredAnimationEventGPU _event)
		{
			if (!IsInTemplate(_event.SourceStableHandle) || combatBehavior == null)
			{
				return;
			}
			if (combatBehavior.IsAttackEventValid(_event.SourceStableHandle, _event.LookTargetStableHandle) && !(World.gatUtilities == null))
			{
				World.gatUtilities.ApplyHealthDelta(_event.instancePosition, _event.SourceStableHandle, _event.LookTargetStableHandle, -1, 1.2f, (GATUtilities.InfoDeltaResult result) =>
				{
					bool flag = result.effectiveDelta >= 0;
					if (!flag)
					{
						ushort num = World.gat.ResolveHandle(_event.LookTargetStableHandle);
						if (num != ushort.MaxValue)
						{
							if (result.currentValue == 0)
							{
								int templateIndexFromPhysical = World.gat.GetTemplateIndexFromPhysical(num);
								Template template = ((templateIndexFromPhysical >= 0) ? World.gat.GetTemplate(templateIndexFromPhysical) : null);
								if (template != null)
								{
									World.gat.DeleteInstance(_event.LookTargetStableHandle);
									World.gatUtilities.CreateTemplateSpawnGroups(template.spawnGroups, result.headPos + UnityEngine.Random.onUnitSphere * 0.5f);
								}
							}
							else
							{
								World.gatRunRandomlyBehavior?.Add(new Handle[1] { _event.LookTargetStableHandle });
								IReadOnlyList<GATTemplateEntry> templateEntries = World.gat.GetTemplateEntries();
								int templateIndexFromPhysical2 = World.gat.GetTemplateIndexFromPhysical(num);
								Template template2 = ((templateIndexFromPhysical2 < 0 || templateEntries == null || templateIndexFromPhysical2 >= templateEntries.Count) ? null : templateEntries[templateIndexFromPhysical2]?.template);
								GATAnimationManager gatAnimationManager = World.gatAnimationManager;
								Handle[] handles = new Handle[1] { _event.LookTargetStableHandle };
								int? motionSetFilterMatch = 0;
								Template templateHint = template2;
								gatAnimationManager.PlayAnimations(handles, AnimationEnum.PAIN, motionSetFilterMatch, filterOnlyWhenIdling: true, null, templateHint);
								if (template2 != null)
								{
									World.gatSightBehavior.AlertInstancesToTarget(alertRadius, templateEntries[templateIndexFromPhysical2], alertMotionSetFilter, _event.SourceStableHandle);
								}
							}
						}
					}
					if (flag)
					{
						World.gatAnimationManager?.CompleteAnimations(new Handle[1] { _event.SourceStableHandle }, AnimationEnum.ATTACK, World.gat?.GetTemplateFromHandle(_event.SourceStableHandle));
					}
				});
			}
			else
			{
				World.gatAnimationManager?.CompleteAnimations(new Handle[1] { _event.SourceStableHandle }, AnimationEnum.ATTACK, World.gat?.GetTemplateFromHandle(_event.SourceStableHandle));
			}
		}

		private void RefreshCachedRanges()
		{
			_cachedSelfTemplateRange = ((World.gat != null) ? World.gat.GetTemplateRanges(templates) : default(GATTemplateRanges));
			_cachedTemplatesToAttackIfHungry = ((World.gat != null) ? World.gat.GetTemplateRanges(templatesItShouldAttackIfHungry) : default(GATTemplateRanges));
			_cachedTemplatesToAttackIfNotHungry = ((World.gat != null) ? World.gat.GetTemplateRanges(templatesItShouldAttackIfNotHungry) : default(GATTemplateRanges));
			_cachedTemplatesToEatIfHungry = ((World.gat != null) ? World.gat.GetTemplateRanges(templatesItShouldEatIfHungry) : default(GATTemplateRanges));
			_cachedTemplatesToFleeFrom = ((World.gat != null) ? World.gat.GetTemplateRanges(templatesItShouldFleeFrom) : default(GATTemplateRanges));
			_cachedTemplatesToHuddleTo = ((World.gat != null) ? World.gat.GetTemplateRanges(templatesItShouldHuddleTo) : default(GATTemplateRanges));
		}

		private void OnHandleDeleted(Handle handle, DeletionReason reason)
		{
			_nextFleeHuddleTimes.Remove(handle);
		}

		private void OnGATSightChange(GATSightBehavior.SightChangeBatch batch)
		{
			if (_autonomousSightBehaviorsEnabled)
			{
				for (int i = 0; i < batch.changes.Length; i++)
				{
					ProcessGATSightChange(batch.changes[i]);
				}
			}
		}

		private void ProcessGATSightChange(GATSightBehavior.SightChange sightEvent)
		{
			Handle sourceHandle = sightEvent.sourceHandle;
			Handle value = sourceHandle;
			Handle? obj = World.playerController?.PossessedHandle;
			if (value == obj)
			{
				return;
			}
			Handle targetHandle = sightEvent.targetHandle;
			if (World.gat == null)
			{
				return;
			}
			ushort physicalIndex = World.gat.ResolveHandle(sourceHandle);
			GATTemplateEntry entryForPhysical = _cachedSelfTemplateRange.GetEntryForPhysical(physicalIndex);
			if (entryForPhysical == null)
			{
				return;
			}
			int templateIndex = World.gat.GetTemplateIndex(entryForPhysical.template);
			if (templateIndex < 0)
			{
				return;
			}
			ushort num = World.gat.ResolveHandle(targetHandle);
			if (num == ushort.MaxValue)
			{
				return;
			}
			bool num2;
			if (sightEvent.sourceHunger == 0)
			{
				num2 = _cachedTemplatesToAttackIfNotHungry.IsWithinRange(num);
			}
			else
			{
				if (_cachedTemplatesToAttackIfHungry.IsWithinRange(num))
				{
					goto IL_00fc;
				}
				if (!_cachedTemplatesToEatIfHungry.IsWithinRange(num))
				{
					goto IL_01b6;
				}
				num2 = World.gatHungerBehavior.HungerType == HungerType.FOOD;
			}
			if (num2)
			{
				goto IL_00fc;
			}
			goto IL_01b6;
			IL_01b6:
			bool flag = _cachedTemplatesToFleeFrom.IsWithinRange(num);
			bool flag2 = !flag && _cachedTemplatesToHuddleTo.IsWithinRange(num);
			if ((!flag && !flag2) || (combatBehavior != null && combatBehavior.IsAssigned(sourceHandle)))
			{
				return;
			}
			GATDumbFleeHuddleBehavior gatFleeHuddleBehavior = World.gatFleeHuddleBehavior;
			if (!(gatFleeHuddleBehavior == null) && (!_nextFleeHuddleTimes.TryGetValue(sourceHandle, out var value2) || !(Time.time < value2)))
			{
				GATAnimationManager gatAnimationManager = World.gatAnimationManager;
				Handle[] handles = new Handle[1] { sourceHandle };
				int? motionSetFilterMatch = 0;
				Template template = entryForPhysical.template;
				gatAnimationManager.PlayAnimations(handles, AnimationEnum.IDLE, motionSetFilterMatch, filterOnlyWhenIdling: true, null, template);
				gatFleeHuddleBehavior.Add(sourceHandle, flag, flag ? fleeTime : huddleTime);
				if (flag && UnityEngine.Random.value < fleeSoundChance)
				{
					PlayFleeSound(sourceHandle);
				}
				_nextFleeHuddleTimes[sourceHandle] = Time.time + Mathf.Max(0f, minFleeHuddleInterval);
			}
			return;
			IL_00fc:
			if (combatBehavior != null && combatBehavior.Attack(new Handle[1] { sourceHandle }, targetHandle, templateIndex, null, null, null, CommandOwnershipKind.AutonomousAttack) != null)
			{
				GATAnimationManager gatAnimationManager2 = World.gatAnimationManager;
				if ((object)gatAnimationManager2 != null)
				{
					Handle[] handles2 = new Handle[1] { sourceHandle };
					int? motionSetFilterMatch2 = 0;
					Template template = entryForPhysical.template;
					gatAnimationManager2.PlayAnimations(handles2, AnimationEnum.ALERT, motionSetFilterMatch2, filterOnlyWhenIdling: true, null, template);
				}
				if (World.gatSightBehavior != null && Time.time >= _nextAlertTime)
				{
					_nextAlertTime = Time.time + 3f;
					World.gatSightBehavior.AlertInstancesToTarget(alertRadius, entryForPhysical, alertMotionSetFilter, targetHandle);
				}
			}
			goto IL_01b6;
		}

		private void PlayFleeSound(Handle source)
		{
			GAT gat = World.gat;
			if (gat == null || World.speechManager == null)
			{
				return;
			}
			gat.GetInstanceMatrixAsync(source, (Matrix4x4? matrix) =>
			{
				if (matrix.HasValue && !(World.gat != gat) && gat.IsHandleValid(source) && !(World.speechManager == null))
				{
					ushort num = gat.ResolveHandle(source);
					if (num != ushort.MaxValue)
					{
						World.speechManager.PlaySpeech(matrix.Value.GetPosition(), AudioGroupEnum.FLEE, num);
					}
				}
			});
		}
	}
}
