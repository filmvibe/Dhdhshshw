using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GAT
{
	public class DayStatusUI : MonoBehaviour
	{
		[Serializable]
		private class DayEventInfo
		{
			public string name;

			public AudioClip audioClip;

			public float timeOfDay;

			private DayEvent dayEvent;

			public DayEvent Event => dayEvent;

			public void Construct(Action onTriggered)
			{
				dayEvent = new DayEvent(timeOfDay);
				dayEvent.onTriggered += onTriggered;
			}

			public bool CheckHasPassed(float currentTimeOfDay, int currentDay)
			{
				if (dayEvent != null)
				{
					return dayEvent.CheckHasPassed(currentTimeOfDay, currentDay);
				}
				return false;
			}
		}

		[SerializeField]
		private TMP_Text title;

		[SerializeField]
		private Image glow;

		[SerializeField]
		private float glowDuration = 1f;

		[SerializeField]
		private AnimationCurve glowAnimationCurve = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.15f, 1f), new Keyframe(1f, 0f));

		[SerializeField]
		private DayEventInfo[] daySections = new DayEventInfo[3]
		{
			new DayEventInfo
			{
				name = "Morning",
				timeOfDay = 6f
			},
			new DayEventInfo
			{
				name = "Evening",
				timeOfDay = 12f
			},
			new DayEventInfo
			{
				name = "Night",
				timeOfDay = 18f
			}
		};

		private DayEvent morningEvent;

		private DayEvent eveningEvent;

		private DayEvent nightEvent;

		private Coroutine glowCoroutine;

		private void Awake()
		{
			if (daySections != null && daySections.Length >= 3)
			{
				morningEvent = ConstructDayEvent(daySections[0]);
				eveningEvent = ConstructDayEvent(daySections[1]);
				nightEvent = ConstructDayEvent(daySections[2]);
				SetGlowAlpha(0f);
			}
		}

		private void Update()
		{
			DayManager dayManager = World.dayManager;
			if (!(dayManager == null))
			{
				morningEvent?.CheckHasPassed(dayManager.CurrentTimeOfDay, dayManager.Day);
				eveningEvent?.CheckHasPassed(dayManager.CurrentTimeOfDay, dayManager.Day);
				nightEvent?.CheckHasPassed(dayManager.CurrentTimeOfDay, dayManager.Day);
			}
		}

		private DayEvent ConstructDayEvent(DayEventInfo info)
		{
			if (info == null)
			{
				return null;
			}
			info.Construct(() =>
			{
				OnDayEventTriggered(info);
			});
			return info.Event;
		}

		private void OnDayEventTriggered(DayEventInfo info)
		{
			if (title != null)
			{
				title.text = info.name;
			}
			World.soundManager?.PlayOneShot(info.audioClip, 0.5f);
			if (glowCoroutine != null)
			{
				StopCoroutine(glowCoroutine);
			}
			glowCoroutine = StartCoroutine(AnimateGlow());
		}

		private IEnumerator AnimateGlow()
		{
			float duration = Mathf.Max(0.001f, glowDuration);
			float elapsed = 0f;
			while (elapsed < duration)
			{
				SetGlowAlpha((glowAnimationCurve == null) ? 0f : glowAnimationCurve.Evaluate(elapsed / duration));
				elapsed += Time.deltaTime;
				yield return null;
			}
			SetGlowAlpha((glowAnimationCurve == null) ? 0f : glowAnimationCurve.Evaluate(1f));
			glowCoroutine = null;
		}

		private void SetGlowAlpha(float alpha)
		{
			if (!(glow == null))
			{
				Color color = glow.color;
				color.a = Mathf.Clamp01(alpha);
				glow.color = color;
			}
		}

		private void OnDisable()
		{
			if (glowCoroutine != null)
			{
				StopCoroutine(glowCoroutine);
				glowCoroutine = null;
			}
			SetGlowAlpha(0f);
		}
	}
}
