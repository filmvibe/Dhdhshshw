using System;
using UnityEngine;

namespace GAT
{
	[CreateAssetMenu(fileName = "TutorialData", menuName = "GAT/Tutorial Data")]
	public class TutorialData : ScriptableObject
	{
		[Serializable]
		public class TutorialStep
		{
			public string miniTitle;

			public string message;

			public string key;

			public InputSprite sprite;

			public bool optional;
		}

		public Sprite[] inputSprites = new Sprite[Enum.GetValues(typeof(InputSprite)).Length];

		public AudioClip tutorialDisplayed;

		public TutorialStep[] tutorialSteps = new TutorialStep[Enum.GetValues(typeof(TutorialEnum)).Length];

		public TutorialStep GetStep(TutorialEnum tutorialId)
		{
			EnsureSerializedData();
			if (tutorialId < TutorialEnum.FOLLOW || (int)tutorialId >= tutorialSteps.Length)
			{
				return null;
			}
			return tutorialSteps[(int)tutorialId];
		}

		public void EnsureSerializedData()
		{
			int length = Enum.GetValues(typeof(InputSprite)).Length;
			if (inputSprites == null || inputSprites.Length != length)
			{
				Array.Resize(ref inputSprites, length);
			}
			int length2 = Enum.GetValues(typeof(TutorialEnum)).Length;
			if (tutorialSteps == null || tutorialSteps.Length != length2)
			{
				Array.Resize(ref tutorialSteps, length2);
			}
			for (int i = 0; i < length2; i++)
			{
				if (tutorialSteps[i] == null)
				{
					tutorialSteps[i] = CreateDefaultStep((TutorialEnum)i);
				}
				else if (string.IsNullOrEmpty(tutorialSteps[i].message))
				{
					CopyDefaultStep(tutorialSteps[i], CreateDefaultStep((TutorialEnum)i));
				}
			}
		}

		private void OnValidate()
		{
			EnsureSerializedData();
		}

		private static void CopyDefaultStep(TutorialStep target, TutorialStep source)
		{
			target.miniTitle = source.miniTitle;
			target.message = source.message;
			target.key = source.key;
			target.sprite = source.sprite;
			target.optional = source.optional;
		}

		private static TutorialStep CreateDefaultStep(TutorialEnum tutorialId)
		{
			TutorialStep tutorialStep = new TutorialStep();
			switch (tutorialId)
			{
			case TutorialEnum.FOLLOW:
				SetStep(tutorialStep, "General", "Press F to Follow", "F", InputSprite.KEY);
				break;
			case TutorialEnum.UNFOLLOW:
				SetStep(tutorialStep, "General", "Press F to Unfollow", "F", InputSprite.KEY);
				break;
			case TutorialEnum.COMMAND_GO_TO:
				SetStep(tutorialStep, "General", "HOLD F to command go to", "F", InputSprite.KEY_HOLD);
				break;
			case TutorialEnum.GRAB:
				SetStep(tutorialStep, "General", "Grab with LEFT", null, InputSprite.MOUSE_LEFT);
				break;
			case TutorialEnum.THROW:
				SetStep(tutorialStep, "General", "HOLD LEFT to throw", null, InputSprite.MOUSE_LEFT);
				break;
			case TutorialEnum.HOLSTER_RIGHT:
				SetStep(tutorialStep, "Grabbing", "Holster with RIGHT", null, InputSprite.MOUSE_RIGHT);
				break;
			case TutorialEnum.UNHOLSTER_RIGHT:
				SetStep(tutorialStep, "Grabbing", "Unholster with RIGHT", null, InputSprite.MOUSE_RIGHT);
				break;
			case TutorialEnum.SCROLL_TOOL:
				SetStep(tutorialStep, "Tools", "SCROLL to change tool", null, InputSprite.MOUSE_MIDDLE);
				break;
			case TutorialEnum.AXE_PICKUP:
				SetStep(tutorialStep, "Axe Tool", "Press E on a plank to command pick up", "E", InputSprite.KEY);
				break;
			case TutorialEnum.AXE_DROPOFF:
				SetStep(tutorialStep, "Axe Tool", "HOLD E to command drop off", "E", InputSprite.KEY_HOLD);
				break;
			case TutorialEnum.BLUEPRINT_MENU:
				SetStep(tutorialStep, "Blueprint Tool", "HOLD RIGHT to open build menu", null, InputSprite.MOUSE_RIGHT);
				break;
			case TutorialEnum.BLUEPRINT_ROTATE:
				SetStep(tutorialStep, "Blueprint Tool", "R to rotate a part.", "R", InputSprite.KEY);
				break;
			case TutorialEnum.BLUEPRINT_MARK:
				SetStep(tutorialStep, "Blueprint Tool", "LEFT to mark a build plan", null, InputSprite.MOUSE_LEFT);
				break;
			case TutorialEnum.BLUEPRINT_DELETE:
				SetStep(tutorialStep, "Blueprint Tool", "RIGHT to delete a build plan", null, InputSprite.MOUSE_RIGHT);
				tutorialStep.optional = true;
				break;
			case TutorialEnum.MALLET_PICKUP:
				SetStep(tutorialStep, "Mallet Tool", "Pick up a plank to complete a build plan", null, InputSprite.MALLET);
				break;
			case TutorialEnum.MALLET_SCROLL:
				SetStep(tutorialStep, "Mallet Tool", "Scroll to Mallet tool while carrying a plank", null, InputSprite.MOUSE_MIDDLE);
				break;
			case TutorialEnum.MALLET_CONSTRUCT:
				SetStep(tutorialStep, "Mallet Tool", "LEFT click on a build plan with a plank to construct it", null, InputSprite.MOUSE_LEFT);
				break;
			case TutorialEnum.AUTO_BUILD:
				SetStep(tutorialStep, "Advanced Commands", "Now press E on a blue build plan to command build", "E", InputSprite.NONE);
				break;
			case TutorialEnum.ATTACK:
				SetStep(tutorialStep, "Attacking", "E on chickens to manually command attack", "E", InputSprite.NONE);
				break;
			case TutorialEnum.PAUSE:
				SetStep(tutorialStep, "General", "Press ESC to open pause menu", "ESC", InputSprite.KEY);
				break;
			}
			return tutorialStep;
		}

		private static void SetStep(TutorialStep step, string title, string text, string key, InputSprite sprite)
		{
			step.miniTitle = title;
			step.message = text;
			step.key = key;
			step.sprite = sprite;
		}
	}
}
