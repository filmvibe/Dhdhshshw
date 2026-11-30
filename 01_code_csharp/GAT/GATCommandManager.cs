using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public class GATCommandManager : MonoBehaviour
	{
		[Header("Pickup Settings")]
		[Tooltip("Lerp speed used when moving carried rigids toward bunch averages.")]
		[SerializeField]
		private float pickupPositionLerpSpeed = 8f;

		[Tooltip("Seconds after pickup command start during which bunch interruptions are ignored.")]
		[SerializeField]
		[Min(0f)]
		private float pickupBreakIgnoreStartupTime = 1.5f;

		private readonly List<GATCommand> _commands = new List<GATCommand>();

		private readonly Dictionary<Type, GATCommand> _commandsByType = new Dictionary<Type, GATCommand>();

		public T GetCommand<T>() where T : GATCommand
		{
			Type typeFromHandle = typeof(T);
			if (_commandsByType.TryGetValue(typeFromHandle, out var value))
			{
				return (T)value;
			}
			return null;
		}

		private void RegisterCommand<T>(T command) where T : GATCommand
		{
			if (command != null)
			{
				Type typeFromHandle = typeof(T);
				_commandsByType[typeFromHandle] = command;
				_commands.Add(command);
			}
		}

		private void Awake()
		{
			RegisterCommand(new GATPickupBehavior(pickupPositionLerpSpeed, pickupBreakIgnoreStartupTime));
			RegisterCommand(new GATStationBehavior());
			RegisterCommand(new GATDropoffBehavior(GetCommand<GATPickupBehavior>()));
			RegisterCommand(new GATAttackBehavior(World.gatSmartCombatBehavior));
			RegisterCommand(new GATMoveBehavior());
		}

		private void OnEnable()
		{
			for (int i = 0; i < _commands.Count; i++)
			{
				_commands[i].OnEnable();
			}
		}

		private void OnDisable()
		{
			for (int i = 0; i < _commands.Count; i++)
			{
				_commands[i].OnDisable();
			}
		}

		private void Update()
		{
			for (int i = 0; i < _commands.Count; i++)
			{
				_commands[i].Tick();
			}
		}

		private void OnDestroy()
		{
			for (int num = _commands.Count - 1; num >= 0; num--)
			{
				_commands[num].OnDestroy();
			}
			_commands.Clear();
			_commandsByType.Clear();
		}
	}
}
