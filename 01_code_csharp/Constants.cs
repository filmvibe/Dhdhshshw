using UnityEngine;

public static class Constants
{
	public static readonly int possessedIndexID = Shader.PropertyToID("_PossessedIndex");

	public static readonly int possessedMovementDirectionXZID = Shader.PropertyToID("_PossessedMovementDirectionXZ");

	public static readonly int possessedMovementSpeedID = Shader.PropertyToID("_PossessedMovementSpeed");

	public static readonly int jumpPhysicalIndexID = Shader.PropertyToID("_JumpPhysicalIndex");

	public static readonly int jumpResultID = Shader.PropertyToID("_JumpResult");

	public static readonly int jumpVelocityID = Shader.PropertyToID("_JumpVelocity");

	public static readonly int dizzyStrengthID = Shader.PropertyToID("_DizzyStrength");

	public static readonly int dizzyRadiusID = Shader.PropertyToID("_DizzyRadius");

	public static readonly int dizzySpeedID = Shader.PropertyToID("_DizzySpeed");

	public static readonly int dizzyTimeID = Shader.PropertyToID("_DizzyTime");

	public static readonly int dizzyBlinkTransitionID = Shader.PropertyToID("_BlinkTransition");

	public static readonly int characterIndexID = Shader.PropertyToID("_CharacterIndex");

	public static readonly int wolfMamaIndexID = Shader.PropertyToID("_WolfMamaIndex");

	public static readonly int mainLightForwardID = Shader.PropertyToID("_MainLightForward");

	public static readonly int uScaleID = Shader.PropertyToID("_UScale");

	public static readonly int attackIntervalID = Shader.PropertyToID("_AttackInterval");

	public static readonly int bunchStiffnessID = Shader.PropertyToID("_BunchStiffness");

	public static readonly int breakDistanceID = Shader.PropertyToID("_BreakDistance");

	public static readonly int cameraPosID = Shader.PropertyToID("_CameraPos");

	public static readonly int capsuleHeightID = Shader.PropertyToID("_CapsuleHeight");

	public static readonly int capsuleRadiusID = Shader.PropertyToID("_CapsuleRadius");

	public static readonly int cellSizeID = Shader.PropertyToID("_CellSize");

	public static readonly int chunkSizeID = Shader.PropertyToID("_ChunkSize");

	public static readonly int collisionMarginID = Shader.PropertyToID("_CollisionMargin");

	public static readonly int combatYHeightID = Shader.PropertyToID("_CombatYHeight");

	public static readonly int enableHeightLinesID = Shader.PropertyToID("_EnableHeightLines");

	public static readonly int currentTimeID = Shader.PropertyToID("_CurrentTime");

	public static readonly int deltaTimeID = Shader.PropertyToID("_DeltaTime");

	public static readonly int sampleJitterID = Shader.PropertyToID("_SampleJitter");

	public static readonly int moveAwayFromPointID = Shader.PropertyToID("_MoveAwayFromPoint");

	public static readonly int densityID = Shader.PropertyToID("_Density");

	public static readonly int flowAlignmentID = Shader.PropertyToID("_FlowAlignment");

	public static readonly int flowLerpingID = Shader.PropertyToID("_FlowLerping");

	public static readonly int flowSpeedID = Shader.PropertyToID("_FlowSpeed");

	public static readonly int steepFrictionID = Shader.PropertyToID("_SteepFriction");

	public static readonly int groundFrictionID = Shader.PropertyToID("_GroundFriction");

	public static readonly int frameStepID = Shader.PropertyToID("_FrameStep");

	public static readonly int gatHeightID = Shader.PropertyToID("_GATHeight");

	public static readonly int gatBlendshapeVertexCountID = Shader.PropertyToID("_GATBlendshapeVertexCount");

	public static readonly int gatBlendshapeSetIndexOffsetsID = Shader.PropertyToID("_GATBlendshapeSetIndexOffsets");

	public static readonly int gatTransitionSpeedID = Shader.PropertyToID("_GATTransitionSpeed");

	public static readonly int gatWidthID = Shader.PropertyToID("_GATWidth");

	public static readonly int globalWindPeriod1ID = Shader.PropertyToID("_GlobalWindPeriod1");

	public static readonly int globalWindPeriod2ID = Shader.PropertyToID("_GlobalWindPeriod2");

	public static readonly int globalWindSpeed2ID = Shader.PropertyToID("_GlobalWindSpeed2");

	public static readonly int globalWindSpeed1ID = Shader.PropertyToID("_GlobalWindSpeed1");

	public static readonly int globalWindStrength1ID = Shader.PropertyToID("_GlobalWindStrength1");

	public static readonly int globalWindStrength2ID = Shader.PropertyToID("_GlobalWindStrength2");

	public static readonly int heightfieldMaxYID = Shader.PropertyToID("_HeightfieldMaxY");

	public static readonly int lookAtBonePosBindID = Shader.PropertyToID("_LookAtBonePosBind");

	public static readonly int lookAtBoneChildBoneEndIndexID = Shader.PropertyToID("_LookAtBoneChildBoneEndIndex");

	public static readonly int lookTargetLerpSpeedID = Shader.PropertyToID("_LookTargetLerpSpeed");

	public static readonly int lookTargetStateSpeedID = Shader.PropertyToID("_LookTargetStateSpeed");

	public static readonly int maxAirNavTimeID = Shader.PropertyToID("_MaxAirNavTime");

	public static readonly int maxGraceSteepTimeID = Shader.PropertyToID("_MaxGraceSteepTime");

	public static readonly int maxFoeDistanceSqID = Shader.PropertyToID("_MaxFoeDistanceSq");

	public static readonly int randomLookStraggleIntervalID = Shader.PropertyToID("_RandomLookStraggleInterval");

	public static readonly int maxCombatRadiusID = Shader.PropertyToID("_MaxCombatRadius");

	public static readonly int maxRadiusSqrID = Shader.PropertyToID("_MaxRadiusSqr");

	public static readonly int maxStepHeightID = Shader.PropertyToID("_MaxStepHeight");

	public static readonly int minRunSpeedSqID = Shader.PropertyToID("_MinRunSpeedSq");

	public static readonly int minWalkSpeedSqID = Shader.PropertyToID("_MinWalkSpeedSq");

	public static readonly int orientToGroundID = Shader.PropertyToID("_OrientToGround");

	public static readonly int randomLookAtMinDotProductID = Shader.PropertyToID("_RandomLookAtMinDotProduct");

	public static readonly int randomLookAtMinSqDistanceID = Shader.PropertyToID("_RandomLookAtMinSqDistance");

	public static readonly int randomLookAtPercentID = Shader.PropertyToID("_RandomLookAtPercent");

	public static readonly int randomnessID = Shader.PropertyToID("_Randomness");

	public static readonly int frameID = Shader.PropertyToID("_Frame");

	public static readonly int frameIndexID = Shader.PropertyToID("_FrameIndex");

	public static readonly int sharedFactionSwitchStrideFrameID = Shader.PropertyToID("_SharedFactionSwitchStrideFrame");

	public static readonly int smallRepulsionRangeID = Shader.PropertyToID("_SmallRepulsionRange");

	public static readonly int bigRepulsionRangeID = Shader.PropertyToID("_BigRepulsionRange");

	public static readonly int smallToLargeRepulsionMultID = Shader.PropertyToID("_SmallToLargeRepulsionMult");

	public static readonly int bigToSmallRepulsionMultID = Shader.PropertyToID("_BigToSmallRepulsionMult");

	public static readonly int largeObjectPhysIndexID = Shader.PropertyToID("_LargeObjectPhysIndex");

	public static readonly int repulsionStrengthID = Shader.PropertyToID("_RepulsionStrength");

	public static readonly int scaleMaxID = Shader.PropertyToID("_ScaleMax");

	public static readonly int scaleMinID = Shader.PropertyToID("_ScaleMin");

	public static readonly int screenEdgeOffsetID = Shader.PropertyToID("_ScreenEdgeOffset");

	public static readonly int hungerIconIndexID = Shader.PropertyToID("_HungerIconIndex");

	public static readonly int sightConeSqRadiusID = Shader.PropertyToID("_SightConeSqRadius");

	public static readonly int sightConeSourceRadiusSqID = Shader.PropertyToID("_SightConeSourceRadiusSq");

	public static readonly int sightConeCosHalfFovID = Shader.PropertyToID("_SightConeCosHalfFov");

	public static readonly int sightStartIndexID = Shader.PropertyToID("_SightStartIndex");

	public static readonly int sharedFactionDeltaStrideFramesID = Shader.PropertyToID("_SharedFactionDeltaStrideFrames");

	public static readonly int maxSightSqDistanceID = Shader.PropertyToID("_MaxSightSqDistance");

	public static readonly int timeStepID = Shader.PropertyToID("_TimeStep");

	public static readonly int worldSpaceOffsetID = Shader.PropertyToID("_WorldSpaceOffset");

	public static readonly int rainRoofHeightsID = Shader.PropertyToID("_RainRoofHeights");

	public static readonly int rainRoofMasksID = Shader.PropertyToID("_RainRoofMasks");

	public static readonly int rainChunkIndicesID = Shader.PropertyToID("_RainChunkIndices");

	public static readonly int rainChunkCountID = Shader.PropertyToID("_RainChunkCount");

	public static readonly int rainDropsPerCellID = Shader.PropertyToID("_RainDropsPerCell");

	public static readonly int rainBottomYID = Shader.PropertyToID("_RainBottomY");

	public static readonly int rainTopYID = Shader.PropertyToID("_RainTopY");

	public static readonly int lookOffsetID = Shader.PropertyToID("_LookOffset");

	public static readonly int footprintBufferID = Shader.PropertyToID("_FootprintBuffer");

	public static readonly int constraintCountID = Shader.PropertyToID("_ConstraintCount");

	public static readonly int instanceCountID = Shader.PropertyToID("_InstanceCount");

	public static readonly int idleAnimationProbabilityID = Shader.PropertyToID("_IdleAnimationProbability");

	public static readonly int footprintAreaAAID = Shader.PropertyToID("_FootprintAreaAA");

	public static readonly int footprintAreaBBID = Shader.PropertyToID("_FootprintAreaBB");

	public static readonly int textureResolutionID = Shader.PropertyToID("_TextureResolution");

	public static readonly int footstepClearAlphaID = Shader.PropertyToID("_FootstepClearAlpha");

	public static readonly int shiftPixelsID = Shader.PropertyToID("_ShiftPixels");

	public static readonly int gatInstanceVelocitiesID = Shader.PropertyToID("_GATInstanceVelocities");

	public static readonly int activeHideHandleID = Shader.PropertyToID("_ActiveHideHandle");

	public static readonly int gatLastTimeOnGroundID = Shader.PropertyToID("_GATLastTimeOnGround");

	public static readonly int hfmInstanceMatricesID = Shader.PropertyToID("_HFM_InstanceMatrices");

	public static readonly int hfmInstanceIndicesID = Shader.PropertyToID("_HFM_InstanceIndices");

	public static readonly int matricesID = Shader.PropertyToID("_Matrices");

	public static readonly int shadowInstanceIndicesID = Shader.PropertyToID("_ShadowInstanceIndices");

	public static readonly int chunkMatrixInfoID = Shader.PropertyToID("_ChunkMatrixInfo");

	public static readonly int removedSlotsID = Shader.PropertyToID("_RemovedSlots");

	public static readonly int newChunksID = Shader.PropertyToID("_NewChunks");

	public static readonly int perChunkCountersID = Shader.PropertyToID("_PerChunkCounters");

	public static readonly int matricesTableID = Shader.PropertyToID("_MatricesTable");

	public static readonly int finalMatricesOutputID = Shader.PropertyToID("_FinalMatricesOutput");

	public static readonly int copySourceDataID = Shader.PropertyToID("_CopySourceData");

	public static readonly int effectsEditsID = Shader.PropertyToID("_EffectsEdits");

	public static readonly int editsID = Shader.PropertyToID("_Edits");

	public static readonly int flowBucketCountsID = Shader.PropertyToID("_FlowBucketCounts");

	public static readonly int flowKeysID = Shader.PropertyToID("_FlowKeys");

	public static readonly int flowValuesID = Shader.PropertyToID("_FlowValues");

	public static readonly int flowInputCellsID = Shader.PropertyToID("_InputCells");

	public static readonly int flowInputFlowsWithPackedEndingsID = Shader.PropertyToID("_InputFlowsWithPackedEndings");

	public static readonly int verticesID = Shader.PropertyToID("_Vertices");

	public static readonly int trianglesID = Shader.PropertyToID("_Triangles");

	public static readonly int gatAnimationInfosID = Shader.PropertyToID("_GATAnimationInfos");

	public static readonly int gatInstanceInfoID = Shader.PropertyToID("_GATInstanceInfo");

	public static readonly int gatInstanceInfoWordsID = Shader.PropertyToID("_GATInstanceInfoWords");

	public static readonly int continueFollowID = Shader.PropertyToID("_ContinueFollow");

	public static readonly int slowMovementID = Shader.PropertyToID("_SlowMovement");

	public static readonly int gatInstanceMatricesID = Shader.PropertyToID("_GATInstanceMatrices");

	public static readonly int fleeHuddleDirectionID = Shader.PropertyToID("_FleeHuddleDirection");

	public static readonly int smallHuddleDistanceID = Shader.PropertyToID("_SmallHuddleDistanceSq");

	public static readonly int largeHuddleDistanceID = Shader.PropertyToID("_LargeHuddleDistanceSq");

	public static readonly int hungryCountID = Shader.PropertyToID("_HungryCount");

	public static readonly int drinkRequestsID = Shader.PropertyToID("_DrinkRequests");

	public static readonly int drinkResultsID = Shader.PropertyToID("_DrinkResults");

	public static readonly int drinkCellCountID = Shader.PropertyToID("_DrinkCellCount");

	public static readonly int minDrinkWaterID = Shader.PropertyToID("_MinDrinkWater");

	public static readonly int effectiveDrinkWaterID = Shader.PropertyToID("_EffectiveDrinkWater");

	public static readonly int factionFilterID = Shader.PropertyToID("_FactionFilter");

	public static readonly int sourcePhysicalIndexID = Shader.PropertyToID("_SourcePhysicalIndex");

	public static readonly int targetPhysicalIndexID = Shader.PropertyToID("_TargetPhysicalIndex");

	public static readonly int maxDistanceToSourceID = Shader.PropertyToID("_MaxDistanceToSource");

	public static readonly int healthDeltaID = Shader.PropertyToID("_HealthDelta");

	public static readonly int hungerDeltaID = Shader.PropertyToID("_HungerDelta");

	public static readonly int iconIndexID = Shader.PropertyToID("_IconIndex");

	public static readonly int resultID = Shader.PropertyToID("_Result");

	public static readonly int gatSubAnimationInfosID = Shader.PropertyToID("_GATSubAnimationInfos");

	public static readonly int gridCellCountsID = Shader.PropertyToID("_GridCellCounts");

	public static readonly int gridParticleIndicesID = Shader.PropertyToID("_GridParticleIndices");

	public static readonly int gridBlockIndicesID = Shader.PropertyToID("_GridBlockIndices");

	public static readonly int collisionGridCellCountsID = Shader.PropertyToID("_CollisionGridCellCounts");

	public static readonly int collisionGridBlockIndicesID = Shader.PropertyToID("_CollisionGridBlockIndices");

	public static readonly int collisionInflateRadiusID = Shader.PropertyToID("_CollisionInflateRadius");

	public static readonly int collisionAlignDotMinID = Shader.PropertyToID("_CollisionAlignDotMin");

	public static readonly int collisionStartIndexID = Shader.PropertyToID("_CollisionStartIndex");

	public static readonly int collisionInstanceCountID = Shader.PropertyToID("_CollisionInstanceCount");

	public static readonly int allBlocksID = Shader.PropertyToID("_AllBlocks");

	public static readonly int gridPairsID = Shader.PropertyToID("_GridPairs");

	public static readonly int gatFramesID = Shader.PropertyToID("_GATFrames");

	public static readonly int gatTriggeredAnimationEventsID = Shader.PropertyToID("_GATTriggeredAnimationEvents");

	public static readonly int gatAnimationClipsID = Shader.PropertyToID("_GATAnimationClips");

	public static readonly int gatPlayGraphID = Shader.PropertyToID("_GATPlayGraph");

	public static readonly int gatSetAnimationCommandsID = Shader.PropertyToID("_GATSetAnimationCommands");

	public static readonly int gatSetMotionIndicesPhysicalIndicesID = Shader.PropertyToID("_GATSetMotionIndicesPhysicalIndices");

	public static readonly int gatBlendshapeOffsetsID = Shader.PropertyToID("_GATBlendshapeOffsets");

	public static readonly int constraintsID = Shader.PropertyToID("_Constraints");

	public static readonly int constraintOutputID = Shader.PropertyToID("_ConstraintOutput");

	public static readonly int correctionBufferID = Shader.PropertyToID("_CorrectionBuffer");

	public static readonly int bunchMembersID = Shader.PropertyToID("_BunchMembers");

	public static readonly int bunchMetadataID = Shader.PropertyToID("_BunchMetadata");

	public static readonly int gatInstanceCellsPackedID = Shader.PropertyToID("_GATInstanceCellsPacked");

	public static readonly int instancePositionsBufferID = Shader.PropertyToID("_InstancePositionsBuffer");

	public static readonly int assignedPhysicalsID = Shader.PropertyToID("_AssignedPhysicals");

	public static readonly int berserkHitForceID = Shader.PropertyToID("_BerserkHitForce");

	public static readonly int berserkDotID = Shader.PropertyToID("_BerserkDot");

	public static readonly int minHitVelocityID = Shader.PropertyToID("_MinHitVelocity");

	public static readonly int berserkerHitResultsAppendID = Shader.PropertyToID("_BerserkerHitResultsAppend");

	public static readonly int appendHungryInstancesID = Shader.PropertyToID("_AppendHungryInstances");

	public static readonly int debugOutputID = Shader.PropertyToID("_DebugOutput");

	public static readonly int debugPlayerCollisionCandidatesID = Shader.PropertyToID("_DebugPlayerCollisionCandidates");

	public static readonly int wolfPendingPairsID = Shader.PropertyToID("_WolfPendingPairs");

	public static readonly int sourcePhysicalIndicesID = Shader.PropertyToID("_SourcePhysicalIndices");

	public static readonly int setCountID = Shader.PropertyToID("_SetCount");

	public static readonly int setLookTargetPhysicalIndexID = Shader.PropertyToID("_SetLookTargetPhysicalIndex");

	public static readonly int setLookTargetStableIndexID = Shader.PropertyToID("_SetLookTargetStableIndex");

	public static readonly int setLookTargetLockedID = Shader.PropertyToID("_SetLookTargetLocked");

	public static readonly int setLookTargetConditionalClearID = Shader.PropertyToID("_SetLookTargetConditionalClear");

	public static readonly int alertStartIndexID = Shader.PropertyToID("_AlertStartIndex");

	public static readonly int alertInstanceCountID = Shader.PropertyToID("_AlertInstanceCount");

	public static readonly int alertRadiusSqID = Shader.PropertyToID("_AlertRadiusSq");

	public static readonly int alertTargetPhysicalIndexID = Shader.PropertyToID("_AlertTargetPhysicalIndex");

	public static readonly int alertTargetStableIndexID = Shader.PropertyToID("_AlertTargetStableIndex");

	public static readonly int alertTemplateFactionID = Shader.PropertyToID("_AlertTemplateFaction");

	public static readonly int alertIdleAnimationCountID = Shader.PropertyToID("_AlertIdleAnimationCount");

	public static readonly int getMotionSetFilterID = Shader.PropertyToID("_GetMotionSetFilter");

	public static readonly int sightEventEpochID = Shader.PropertyToID("_SightEventEpoch");

	public static readonly int combatEventAppendID = Shader.PropertyToID("_CombatEventAppend");

	public static readonly int alphaID = Shader.PropertyToID("_Alpha");

	public static readonly int baseColorID = Shader.PropertyToID("_BaseColor");

	public static readonly int cornerColorID = Shader.PropertyToID("_CornerColor");

	public static readonly int targetCornerPosID = Shader.PropertyToID("_TargetCornerPos");

	public static readonly int combatStatesID = Shader.PropertyToID("_CombatStates");

	public static readonly int flagCmdsID = Shader.PropertyToID("_FlagCmds");

	public static readonly int ratIndicesID = Shader.PropertyToID("_RatIndices");

	public static readonly int gatInstanceIndicesID = Shader.PropertyToID("_GATInstanceIndices");

	public static readonly int randomTargetsID = Shader.PropertyToID("_RandomTargets");

	public static readonly int outputSpeakersID = Shader.PropertyToID("_OutputSpeakers");

	public static readonly int processSpeechBufferID = Shader.PropertyToID("_ProcessSpeechBuffer");

	public static readonly int audioGroupPhonemeDataID = Shader.PropertyToID("_AudioGroupPhonemeData");

	public static readonly int completionCounterID = Shader.PropertyToID("_CompletionCounter");

	public static readonly int stationEntriesID = Shader.PropertyToID("_StationEntries");

	public static readonly int newOtherSeenAppendID = Shader.PropertyToID("_NewOtherSeenAppend");

	public static readonly int debugCellsID = Shader.PropertyToID("_DebugCells");

	public static readonly int targetPhysicalIndicesID = Shader.PropertyToID("_TargetPhysicalIndices");

	public static readonly int fakeGATPhysicalIndicesID = Shader.PropertyToID("_FakeGATPhysicalIndices");

	public static readonly int fakeGATPositionResultsID = Shader.PropertyToID("_FakeGATPositionResults");

	public static readonly int lastEnemyPositionsID = Shader.PropertyToID("_LastEnemyPositions");

	public static readonly int validPlayerLookTargetsID = Shader.PropertyToID("_ValidPlayerLookTargets");

	public static readonly int atlasSourceTextureID = Shader.PropertyToID("_SourceTexture");

	public static readonly int atlasTargetTextureID = Shader.PropertyToID("_TargetTexture");

	public static readonly int atlasOriginID = Shader.PropertyToID("_AtlasOrigin");

	public static readonly int idleAnimationCountID = Shader.PropertyToID("_IdleAnimationCount");

	public static readonly int inAirFairFallAnimationID = Shader.PropertyToID("_InAirFallAnimation");

	public static readonly int fallGetUpAnimationID = Shader.PropertyToID("_FallGetUpAnimation");

	public static readonly int swimmingAnimationID = Shader.PropertyToID("_SwimmingAnimation");

	public static readonly int lookAtBoneBindPosID = Shader.PropertyToID("_LookAtBoneBindPos");

	public static readonly int totalInstanceCountID = Shader.PropertyToID("_TotalInstanceCount");

	public static readonly int playerSampleCellXID = Shader.PropertyToID("_PlayerSampleCellX");

	public static readonly int playerSampleCellYID = Shader.PropertyToID("_PlayerSampleCellY");

	public static readonly int playerSampleCellZID = Shader.PropertyToID("_PlayerSampleCellZ");

	public static readonly int templateStartIndexID = Shader.PropertyToID("_TemplateStartIndex");

	public static readonly int motionSetZeroPackedIndicesID = Shader.PropertyToID("_MotionSetZeroPackedIndices");

	public static readonly int templateEndIndexID = Shader.PropertyToID("_TemplateEndIndex");

	public static readonly int playerSampleRadiusSqID = Shader.PropertyToID("_PlayerSampleRadiusSq");

	public static readonly int smartCombatStatesID = Shader.PropertyToID("_SmartCombatStates");

	public static readonly int dumbCombatStatesID = Shader.PropertyToID("_DumbCombatStates");

	public static readonly int relayoutIndexOffsetsID = Shader.PropertyToID("_RelayoutIndexOffsets");

	public static readonly int relayoutOldCountID = Shader.PropertyToID("_RelayoutOldCount");

	public static readonly int relayoutSrc4ID = Shader.PropertyToID("_RelayoutSrc4");

	public static readonly int relayoutDst4ID = Shader.PropertyToID("_RelayoutDst4");

	public static readonly int relayoutSrc8ID = Shader.PropertyToID("_RelayoutSrc8");

	public static readonly int relayoutDst8ID = Shader.PropertyToID("_RelayoutDst8");

	public static readonly int relayoutSrc12ID = Shader.PropertyToID("_RelayoutSrc12");

	public static readonly int relayoutDst12ID = Shader.PropertyToID("_RelayoutDst12");

	public static readonly int relayoutSrc64ID = Shader.PropertyToID("_RelayoutSrc64");

	public static readonly int relayoutDst64ID = Shader.PropertyToID("_RelayoutDst64");

	public static readonly int relayoutSrc72ID = Shader.PropertyToID("_RelayoutSrc72");

	public static readonly int relayoutDst72ID = Shader.PropertyToID("_RelayoutDst72");

	public static readonly int remapIndicesID = Shader.PropertyToID("_RemapIndices");

	public static readonly int remapCountID = Shader.PropertyToID("_RemapCount");

	public static readonly int remapOldCountID = Shader.PropertyToID("_RemapOldCount");

	public static readonly int remapSentinelID = Shader.PropertyToID("_RemapSentinel");

	public static readonly int remapLookInfoBufferID = Shader.PropertyToID("_RemapLookInfoBuffer");

	public static readonly int _LightsBuffer = Shader.PropertyToID("_LightsBuffer");

	public static readonly int _LightCount = Shader.PropertyToID("_LightCount");

	public static readonly int _MaxLightRadius = Shader.PropertyToID("_MaxLightRadius");

	public static readonly int _AllBlocks = Shader.PropertyToID("_AllBlocks");

	public static readonly int _GridCellCounts = Shader.PropertyToID("_GridCellCounts");

	public static readonly int _GridBlockIndices = Shader.PropertyToID("_GridBlockIndices");

	public static readonly int _CellSize = Shader.PropertyToID("_CellSize");

	public static readonly int _BlockCount = Shader.PropertyToID("_BlockCount");

	public static readonly int agentCountID = Shader.PropertyToID("_AgentCount");

	public static readonly int combatAgentOffsetID = Shader.PropertyToID("_CombatAgentOffset");

	public static readonly int animCountID = Shader.PropertyToID("_AnimCount");

	public static readonly int assignedCountID = Shader.PropertyToID("_AssignedCount");

	public static readonly int atlasID = Shader.PropertyToID("_Atlas");

	public static readonly int baseMapID = Shader.PropertyToID("_BaseMap");

	public static readonly int boundsRadiusID = Shader.PropertyToID("_BoundsRadius");

	public static readonly int cameraChunkXID = Shader.PropertyToID("_CameraChunkX");

	public static readonly int cameraChunkZID = Shader.PropertyToID("_CameraChunkZ");

	public static readonly int cameraPositionID = Shader.PropertyToID("_CameraPosition");

	public static readonly int cellMaxYID = Shader.PropertyToID("_CellMaxY");

	public static readonly int cellMinYID = Shader.PropertyToID("_CellMinY");

	public static readonly int centerID = Shader.PropertyToID("_Center");

	public static readonly int chunkRadiusSqID = Shader.PropertyToID("_ChunkRadiusSq");

	public static readonly int cmdCountID = Shader.PropertyToID("_CmdCount");

	public static readonly int propLedgerID = Shader.PropertyToID("_PropLedger");

	public static readonly int propLedgerReadID = Shader.PropertyToID("_PropLedgerRead");

	public static readonly int propEditsID = Shader.PropertyToID("_PropEdits");

	public static readonly int propEditCountID = Shader.PropertyToID("_PropEditCount");

	public static readonly int propTypeCountsID = Shader.PropertyToID("_PropTypeCounts");

	public static readonly int propQueryCellsID = Shader.PropertyToID("_PropQueryCells");

	public static readonly int propQueryResultsID = Shader.PropertyToID("_PropQueryResults");

	public static readonly int propQueryCountID = Shader.PropertyToID("_PropQueryCount");

	public static readonly int propLedgerSidePixelsID = Shader.PropertyToID("_PropLedgerSidePixels");

	public static readonly int propLedgerMinXID = Shader.PropertyToID("_PropLedgerMinX");

	public static readonly int propLedgerMinZID = Shader.PropertyToID("_PropLedgerMinZ");

	public static readonly int propLedgerSerializationID = Shader.PropertyToID("_PropLedgerSerialization");

	public static readonly int propWindowSideCellsID = Shader.PropertyToID("_PropWindowSideCells");

	public static readonly int propOriginXID = Shader.PropertyToID("_PropOriginX");

	public static readonly int propOriginZID = Shader.PropertyToID("_PropOriginZ");

	public static readonly int propRegionMinXID = Shader.PropertyToID("_PropRegionMinX");

	public static readonly int propRegionMinZID = Shader.PropertyToID("_PropRegionMinZ");

	public static readonly int propRegionMaxXID = Shader.PropertyToID("_PropRegionMaxX");

	public static readonly int propRegionMaxZID = Shader.PropertyToID("_PropRegionMaxZ");

	public static readonly int propCountDeltaID = Shader.PropertyToID("_PropCountDelta");

	public static readonly int proceduralMapID = Shader.PropertyToID("_ProceduralMap");

	public static readonly int proceduralMapSidePixelsID = Shader.PropertyToID("_ProceduralMapSidePixels");

	public static readonly int proceduralMapMinXID = Shader.PropertyToID("_ProceduralMapMinX");

	public static readonly int proceduralMapMinZID = Shader.PropertyToID("_ProceduralMapMinZ");

	public static readonly int proceduralMapSeedID = Shader.PropertyToID("_ProceduralMapSeed");

	public static readonly int proceduralMapDensityID = Shader.PropertyToID("_ProceduralMapDensity");

	public static readonly int proceduralMapSparsityID = Shader.PropertyToID("_ProceduralMapSparsity");

	public static readonly int proceduralMapPerlinSizeID = Shader.PropertyToID("_ProceduralMapPerlinSize");

	public static readonly int proceduralMapMaxSlopeID = Shader.PropertyToID("_ProceduralMapMaxSlope");

	public static readonly int proceduralMapPropLaneID = Shader.PropertyToID("_ProceduralMapPropLane");

	public static readonly int proceduralWaterLedgerID = Shader.PropertyToID("_ProceduralWaterLedger");

	public static readonly int proceduralWaterLedgerSidePixelsID = Shader.PropertyToID("_ProceduralWaterLedgerSidePixels");

	public static readonly int proceduralWaterAmountID = Shader.PropertyToID("_ProceduralWaterAmount");

	public static readonly int proceduralWaterSettlePhaseID = Shader.PropertyToID("_ProceduralWaterSettlePhase");

	public static readonly int proceduralWaterSettlePruneID = Shader.PropertyToID("_ProceduralWaterSettlePrune");

	public static readonly int proceduralHeightfieldSeedID = Shader.PropertyToID("_ProceduralHeightfieldSeed");

	public static readonly int proceduralHeightfieldBaseHeightID = Shader.PropertyToID("_ProceduralHeightfieldBaseHeight");

	public static readonly int proceduralHeightfieldBaseAmplitudeID = Shader.PropertyToID("_ProceduralHeightfieldBaseAmplitude");

	public static readonly int proceduralHeightfieldFrequencyID = Shader.PropertyToID("_ProceduralHeightfieldFrequency");

	public static readonly int proceduralHeightfieldOctavesID = Shader.PropertyToID("_ProceduralHeightfieldOctaves");

	public static readonly int proceduralHeightfieldGainID = Shader.PropertyToID("_ProceduralHeightfieldGain");

	public static readonly int proceduralHeightfieldLacunarityID = Shader.PropertyToID("_ProceduralHeightfieldLacunarity");

	public static readonly int proceduralHeightfieldScaleID = Shader.PropertyToID("_ProceduralHeightfieldScale");

	public static readonly int proceduralHeightfieldStrengthID = Shader.PropertyToID("_ProceduralHeightfieldStrength");

	public static readonly int proceduralHeightfieldGullyWeightID = Shader.PropertyToID("_ProceduralHeightfieldGullyWeight");

	public static readonly int proceduralHeightfieldGullyDirtCarveoutID = Shader.PropertyToID("_ProceduralHeightfieldGullyDirtCarveout");

	public static readonly int proceduralHeightfieldDetailID = Shader.PropertyToID("_ProceduralHeightfieldDetail");

	public static readonly int proceduralHeightfieldRoundingID = Shader.PropertyToID("_ProceduralHeightfieldRounding");

	public static readonly int proceduralHeightfieldOnsetID = Shader.PropertyToID("_ProceduralHeightfieldOnset");

	public static readonly int proceduralHeightfieldAssumedSlopeID = Shader.PropertyToID("_ProceduralHeightfieldAssumedSlope");

	public static readonly int proceduralHeightfieldCellScaleID = Shader.PropertyToID("_ProceduralHeightfieldCellScale");

	public static readonly int proceduralHeightfieldNormalizationID = Shader.PropertyToID("_ProceduralHeightfieldNormalization");

	public static readonly int proceduralHeightfieldErosionOctavesID = Shader.PropertyToID("_ProceduralHeightfieldErosionOctaves");

	public static readonly int proceduralHeightfieldErosionGainID = Shader.PropertyToID("_ProceduralHeightfieldErosionGain");

	public static readonly int proceduralHeightfieldErosionLacunarityID = Shader.PropertyToID("_ProceduralHeightfieldErosionLacunarity");

	public static readonly int proceduralHeightfieldOffsetID = Shader.PropertyToID("_ProceduralHeightfieldOffset");

	public static readonly int propTypeConfigsID = Shader.PropertyToID("_PropTypeConfigs");

	public static readonly int propRenderOriginID = Shader.PropertyToID("_PropRenderOrigin");

	public static readonly int propPackedYMinID = Shader.PropertyToID("_PropPackedYMin");

	public static readonly int propPackedYMaxID = Shader.PropertyToID("_PropPackedYMax");

	public static readonly int propRenderLodConfigsID = Shader.PropertyToID("_PropRenderLodConfigs");

	public static readonly int propRenderOutputID = Shader.PropertyToID("_PropRenderOutput");

	public static readonly int propRenderRangesID = Shader.PropertyToID("_PropRenderRanges");

	public static readonly int propRenderCursorsID = Shader.PropertyToID("_PropRenderCursors");

	public static readonly int propRenderRangeIndexID = Shader.PropertyToID("_PropRenderRangeIndex");

	public static readonly int propDrawArgsID = Shader.PropertyToID("_PropDrawArgs");

	public static readonly int propRenderRangeCountID = Shader.PropertyToID("_PropRenderRangeCount");

	public static readonly int propRenderTypeCountID = Shader.PropertyToID("_PropRenderTypeCount");

	public static readonly int propRenderMaxLodCountID = Shader.PropertyToID("_PropRenderMaxLodCount");

	public static readonly int propRenderCapacityID = Shader.PropertyToID("_PropRenderCapacity");

	public static readonly int propViewPixelMinXID = Shader.PropertyToID("_PropViewPixelMinX");

	public static readonly int propViewPixelMinZID = Shader.PropertyToID("_PropViewPixelMinZ");

	public static readonly int propViewPixelWidthID = Shader.PropertyToID("_PropViewPixelWidth");

	public static readonly int propViewPixelHeightID = Shader.PropertyToID("_PropViewPixelHeight");

	public static readonly int cameraForwardID = Shader.PropertyToID("_CameraForward");

	public static readonly int waterWindowReadID = Shader.PropertyToID("_WaterWindowRead");

	public static readonly int waterWindowPreviousID = Shader.PropertyToID("_WaterWindowPrevious");

	public static readonly int waterWindowCurrentID = Shader.PropertyToID("_WaterWindowCurrent");

	public static readonly int waterFlowWindowReadID = Shader.PropertyToID("_WaterFlowWindowRead");

	public static readonly int waterFlowWindowWriteID = Shader.PropertyToID("_WaterFlowWindowWrite");

	public static readonly int waterFlowWindowPreviousID = Shader.PropertyToID("_WaterFlowWindowPrevious");

	public static readonly int waterFlowWindowCurrentID = Shader.PropertyToID("_WaterFlowWindowCurrent");

	public static readonly int waterWindowInterpolationID = Shader.PropertyToID("_WaterWindowInterpolation");

	public static readonly int waterWindowWriteID = Shader.PropertyToID("_WaterWindowWrite");

	public static readonly int waterWindowOriginXID = Shader.PropertyToID("_WaterWindowOriginX");

	public static readonly int waterWindowOriginZID = Shader.PropertyToID("_WaterWindowOriginZ");

	public static readonly int waterWindowResolutionID = Shader.PropertyToID("_WaterWindowResolution");

	public static readonly int waterFlowRateID = Shader.PropertyToID("_WaterFlowRate");

	public static readonly int waterFlowPhaseID = Shader.PropertyToID("_WaterFlowPhase");

	public static readonly int waterFlowDirectionResponseID = Shader.PropertyToID("_WaterFlowDirectionResponse");

	public static readonly int waterFlowMinimumDropID = Shader.PropertyToID("_WaterFlowMinimumDrop");

	public static readonly int waterFlowFullDropID = Shader.PropertyToID("_WaterFlowFullDrop");

	public static readonly int minCarveWaterAmountID = Shader.PropertyToID("_MinCarveWaterAmount");

	public static readonly int carvedCellsID = Shader.PropertyToID("_CarvedCells");

	public static readonly int waterMaxDepthID = Shader.PropertyToID("_WaterMaxDepth");

	public static readonly int minWaterSpeedForForceID = Shader.PropertyToID("_MinWaterSpeedForForce");

	public static readonly int maxWaterForceID = Shader.PropertyToID("_MaxWaterForce");

	public static readonly int instanceBuoyancyID = Shader.PropertyToID("_InstanceBuoyancy");

	public static readonly int submersionSwimStateThresholdID = Shader.PropertyToID("_SubmersionSwimStateThreshold");

	public static readonly int waterVerticalDampeningID = Shader.PropertyToID("_WaterVerticalDampening");

	public static readonly int waterHorizDampeningID = Shader.PropertyToID("_WaterHorizDampening");

	public static readonly int waterSplashEventsID = Shader.PropertyToID("_WaterSplashEvents");

	public static readonly int emitSplashEventsID = Shader.PropertyToID("_EmitSplashEvents");

	public static readonly int sendDefaultDrinkCheckID = Shader.PropertyToID("_SendDefaultDrinkCheck");

	public static readonly int splashCameraPositionID = Shader.PropertyToID("_SplashCameraPosition");

	public static readonly int minSplashDistanceSqID = Shader.PropertyToID("_MinSplashDistanceSq");

	public static readonly int splashSmallVelSqID = Shader.PropertyToID("_SplashSmallVelSq");

	public static readonly int splashMedVelSqID = Shader.PropertyToID("_SplashMedVelSq");

	public static readonly int splashBigVelSqID = Shader.PropertyToID("_SplashBigVelSq");

	public static readonly int waterSplashInstancesID = Shader.PropertyToID("_WaterSplashInstances");

	public static readonly int animationTimeID = Shader.PropertyToID("_AnimationTime");

	public static readonly int animationScrollLengthID = Shader.PropertyToID("_AnimationScrollLength");

	public static readonly int waterSpawnPixelID = Shader.PropertyToID("_WaterSpawnPixel");

	public static readonly int waterSpawnAmountID = Shader.PropertyToID("_WaterSpawnAmount");

	public static readonly int waterNavChunksID = Shader.PropertyToID("_WaterNavChunks");

	public static readonly int waterNavChunkResolutionID = Shader.PropertyToID("_WaterNavChunkResolution");

	public static readonly int waterNavYOffsetID = Shader.PropertyToID("_WaterNavYOffset");

	public static readonly int waterQueryResultsID = Shader.PropertyToID("_WaterQueryResults");

	public static readonly int waterQueryCameraPositionID = Shader.PropertyToID("_WaterQueryCameraPosition");

	public static readonly int waterQueryCameraDirectionID = Shader.PropertyToID("_WaterQueryCameraDirection");

	public static readonly int waterQueryCenterCellID = Shader.PropertyToID("_WaterQueryCenterCell");

	public static readonly int waterQueryKernelSizeID = Shader.PropertyToID("_WaterQueryKernelSize");

	public static readonly int propTypeIndexID = Shader.PropertyToID("_PropTypeIndex");

	public static readonly int propOcclusionDepthTextureID = Shader.PropertyToID("_PropOcclusionDepthTexture");

	public static readonly int commandAnimationMotionSetID = Shader.PropertyToID("_CommandAnimationMotionSet");

	public static readonly int copyEffectsDepthID = Shader.PropertyToID("_CopyEffectsDepth");

	public static readonly int copyEffectsWidthID = Shader.PropertyToID("_CopyEffectsWidth");

	public static readonly int copyMapDepthID = Shader.PropertyToID("_CopyMapDepth");

	public static readonly int copyMapWidthID = Shader.PropertyToID("_CopyMapWidth");

	public static readonly int cullID = Shader.PropertyToID("_Cull");

	public static readonly int cullResultsID = Shader.PropertyToID("_CullResults");

	public static readonly int cutoffID = Shader.PropertyToID("_Cutoff");

	public static readonly int editCountID = Shader.PropertyToID("_EditCount");

	public static readonly int effectsCopySourceID = Shader.PropertyToID("_EffectsCopySource");

	public static readonly int effectsDispatchWidthID = Shader.PropertyToID("_EffectsDispatchWidth");

	public static readonly int effectsEditCountID = Shader.PropertyToID("_EffectsEditCount");

	public static readonly int effectsModifyTexID = Shader.PropertyToID("_EffectsModifyTex");

	public static readonly int effectsTextureDepthID = Shader.PropertyToID("_EffectsTextureDepth");

	public static readonly int effectsTextureWidthID = Shader.PropertyToID("_EffectsTextureWidth");

	public static readonly int terrainLifecycleWaterLedgerID = Shader.PropertyToID("_TerrainLifecycleWaterLedger");

	public static readonly int terrainLifecycleDryChanceID = Shader.PropertyToID("_TerrainLifecycleDryChance");

	public static readonly int terrainLifecycleGrassSpreadChanceID = Shader.PropertyToID("_TerrainLifecycleGrassSpreadChance");

	public static readonly int terrainLifecycleGrassSpreadVertToleranceID = Shader.PropertyToID("_TerrainLifecycleGrassSpreadVertTolerance");

	public static readonly int terrainLifecycleMinWaterEvaporationID = Shader.PropertyToID("_TerrainLifecycleMinWaterEvaporation");

	public static readonly int terrainLifecycleSeedID = Shader.PropertyToID("_TerrainLifecycleSeed");

	public static readonly int entryCountID = Shader.PropertyToID("_EntryCount");

	public static readonly int expectedFlowFieldIndexID = Shader.PropertyToID("_ExpectedFlowFieldIndex");

	public static readonly int flowEntryCountID = Shader.PropertyToID("_FlowEntryCount");

	public static readonly int flowFieldCapacityID = Shader.PropertyToID("_FlowFieldCapacity");

	public static readonly int flowFieldID = Shader.PropertyToID("_FlowFieldId");

	public static readonly int flowFieldIndexID = Shader.PropertyToID("_FlowFieldIndex");

	public static readonly int frameSeedID = Shader.PropertyToID("_FrameSeed");

	public static readonly int framesPerAxisID = Shader.PropertyToID("_FramesPerAxis");

	public static readonly int gatTexID = Shader.PropertyToID("_GATTex");

	public static readonly int grabMaxDistanceID = Shader.PropertyToID("_GrabMaxDistance");

	public static readonly int grabRayDirectionID = Shader.PropertyToID("_GrabRayDirection");

	public static readonly int grabRayOriginID = Shader.PropertyToID("_GrabRayOrigin");

	public static readonly int grabResultCandidatesID = Shader.PropertyToID("_GrabResultCandidates");

	public static readonly int gridSizeID = Shader.PropertyToID("_GridSize");

	public static readonly int heightfieldEffectsTexID = Shader.PropertyToID("_HeightfieldEffectsTex");

	public static readonly int heightfieldMapDepthID = Shader.PropertyToID("_HeightfieldMapDepth");

	public static readonly int heightfieldMapWidthID = Shader.PropertyToID("_HeightfieldMapWidth");

	public static readonly int heightfieldMinXID = Shader.PropertyToID("_HeightfieldMinX");

	public static readonly int heightfieldMinZID = Shader.PropertyToID("_HeightfieldMinZ");

	public static readonly int heightfieldModifyTexID = Shader.PropertyToID("_HeightfieldModifyTex");

	public static readonly int heightfieldTexID = Shader.PropertyToID("_HeightfieldTex");

	public static readonly int instanceOffsetID = Shader.PropertyToID("_InstanceOffset");

	public static readonly int lodMaxID = Shader.PropertyToID("_LODMax");

	public static readonly int lodMinID = Shader.PropertyToID("_LODMin");

	public static readonly int lookAtBoneIndexID = Shader.PropertyToID("_LookAtBoneIndex");

	public static readonly int mainTexID = Shader.PropertyToID("_MainTex");

	public static readonly int manualRepulsionCountID = Shader.PropertyToID("_ManualRepulsionCount");

	public static readonly int maxChunkCoordinateID = Shader.PropertyToID("_MaxChunkCoordinate");

	public static readonly int maxSlotsID = Shader.PropertyToID("_MaxSlots");

	public static readonly int meshVisibilityTexID = Shader.PropertyToID("_MeshVisibilityTex");

	public static readonly int minChunkCoordinateID = Shader.PropertyToID("_MinChunkCoordinate");

	public static readonly int minGATInstanceSqDistanceForSoundID = Shader.PropertyToID("_MinGATInstanceSqDistanceForSound");

	public static readonly int newChunkCountID = Shader.PropertyToID("_NewChunkCount");

	public static readonly int overTexID = Shader.PropertyToID("_OverTex");

	public static readonly int pairsCountID = Shader.PropertyToID("_PairsCount");

	public static readonly int precomputedSamplePointID = Shader.PropertyToID("_PrecomputedSamplePoint");

	public static readonly int randomWaveSpeedID = Shader.PropertyToID("_RandomWaveSpeed");

	public static readonly int removedChunkCountID = Shader.PropertyToID("_RemovedChunkCount");

	public static readonly int restoreCommandsID = Shader.PropertyToID("_RestoreCommands");

	public static readonly int restoreCountID = Shader.PropertyToID("_RestoreCount");

	public static readonly int setAnimationAnimIndexID = Shader.PropertyToID("_SetAnimationAnimIndex");

	public static readonly int setAnimationStartFrameID = Shader.PropertyToID("_SetAnimationStartFrame");

	public static readonly int setAnimationDistanceOriginID = Shader.PropertyToID("_SetAnimationDistanceOrigin");

	public static readonly int setAnimationDistanceSqID = Shader.PropertyToID("_SetAnimationDistanceSq");

	public static readonly int setAnimationRangeCountID = Shader.PropertyToID("_SetAnimationRangeCount");

	public static readonly int setInstanceMatrixPhysicalIndexID = Shader.PropertyToID("_SetInstanceMatrixPhysicalIndex");

	public static readonly int setInstanceMatrixValueID = Shader.PropertyToID("_SetInstanceMatrixValue");

	public static readonly int setMotionIndicesAssignIdleAsAnimationID = Shader.PropertyToID("_SetMotionIndicesAssignIdleAsAnimation");

	public static readonly int setMotionIndicesCommandCountID = Shader.PropertyToID("_SetMotionIndicesCommandCount");

	public static readonly int shadowOBBHalfExtentsID = Shader.PropertyToID("_ShadowOBBHalfExtents");

	public static readonly int shadowOBBWorldToLocalID = Shader.PropertyToID("_ShadowOBBWorldToLocal");

	public static readonly int speakerCountID = Shader.PropertyToID("_SpeakerCount");

	public static readonly int speechEntryCountID = Shader.PropertyToID("_SpeechEntryCount");

	public static readonly int speedID = Shader.PropertyToID("_Speed");

	public static readonly int startIndexID = Shader.PropertyToID("_StartIndex");

	public static readonly int targetCountID = Shader.PropertyToID("_TargetCount");

	public static readonly int templateCountID = Shader.PropertyToID("_TemplateCount");

	public static readonly int templateIndexID = Shader.PropertyToID("_TemplateIndex");

	public static readonly int templateStartID = Shader.PropertyToID("_TemplateStart");

	public static readonly int tileID = Shader.PropertyToID("_Tile");

	public static readonly int tileLightCountsID = Shader.PropertyToID("_TileLightCounts");

	public static readonly int tileLightIndicesID = Shader.PropertyToID("_TileLightIndices");

	public static readonly int tileCountID = Shader.PropertyToID("_TileCount");

	public static readonly int sourceDepthTextureID = Shader.PropertyToID("_SourceDepthTexture");

	public static readonly int sourceDepthSizeID = Shader.PropertyToID("_SourceDepthSize");

	public static readonly int invViewProjID = Shader.PropertyToID("_InvViewProj");

	public static readonly int cameraPosWSID = Shader.PropertyToID("_CameraPosWS");

	public static readonly int fogColorID = Shader.PropertyToID("_FogColor");

	public static readonly int fogStartID = Shader.PropertyToID("_FogStart");

	public static readonly int fogEndID = Shader.PropertyToID("_FogEnd");

	public static readonly int fogHeightID = Shader.PropertyToID("_FogHeight");

	public static readonly int storageYFlipID = Shader.PropertyToID("_StorageYFlip");

	public static readonly int dilatedDepthTextureID = Shader.PropertyToID("_DilatedDepthTexture");

	public static readonly int dilatedDepthSizeID = Shader.PropertyToID("_DilatedDepthSize");

	public static readonly int emptyDepthValueID = Shader.PropertyToID("_EmptyDepthValue");

	public static readonly int debugDepthMaxID = Shader.PropertyToID("_HFM_DebugDepthMax");

	public static readonly int factionIndexID = Shader.PropertyToID("_FactionIndex");

	public static readonly int outputLightingID = Shader.PropertyToID("_OutputLighting");

	public static readonly int outputSizeID = Shader.PropertyToID("_OutputSize");

	public static readonly int viewProjID = Shader.PropertyToID("_ViewProj");

	public static readonly int ambientColorID = Shader.PropertyToID("_AmbientColor");

	public static readonly int lightingTexSizeID = Shader.PropertyToID("_LightingTexSize");

	public static readonly int tileDepthBoundsID = Shader.PropertyToID("_TileDepthBounds");

	public static readonly int tileDepthBoundsROID = Shader.PropertyToID("_TileDepthBoundsRO");

	public static readonly int outlineColorID = Shader.PropertyToID("_OutlineColor");

	public static readonly int outlineWidthID = Shader.PropertyToID("_OutlineWidth");

	public static readonly int skyTintID = Shader.PropertyToID("_SkyTint");

	public static readonly int sunTintID = Shader.PropertyToID("_SunTint");

	public static readonly int cloudTintID = Shader.PropertyToID("_CloudTint");

	public static readonly int cloudDensityID = Shader.PropertyToID("_Density");

	public static readonly int cloudVolumetricID = Shader.PropertyToID("_CloudVolumetricStrength");

	public static readonly int enableCloudTriCullID = Shader.PropertyToID("_EnableCloudTriCull");

	public static readonly int cloudColor1ID = Shader.PropertyToID("_Color1");

	public static readonly int cloudColor2ID = Shader.PropertyToID("_Color2");

	public static readonly int atmosphereThicknessID = Shader.PropertyToID("_AtmosphereThickness");

	public static readonly int skyFogID = Shader.PropertyToID("_SkyFog");

	public static readonly int skySunVisibilityID = Shader.PropertyToID("_SkySunVisibility");

	public static readonly int cloudTextureID = Shader.PropertyToID("_CloudTexture");

	public static readonly int cloudTextureResolutionID = Shader.PropertyToID("_CloudTextureResolution");

	public static readonly int cloudSeedID = Shader.PropertyToID("_CloudSeed");

	public static readonly int cloudBlocksID = Shader.PropertyToID("_CloudBlocks");

	public static readonly int cloudOriginID = Shader.PropertyToID("_CloudOrigin");

	public static readonly int cloudRotationID = Shader.PropertyToID("_CloudRotation");

	public static readonly int cloudScaleID = Shader.PropertyToID("_CloudScale");

	public static readonly int cloudMeshResolutionID = Shader.PropertyToID("_CloudMeshResolution");

	public static readonly int lightningWorldPosID = Shader.PropertyToID("_LightningWorldPos");

	public static readonly int lightningID = Shader.PropertyToID("_Lightning");

	public static readonly int lightningSizeID = Shader.PropertyToID("_LightningSize");

	public static readonly int perlinNoiseScaleID = Shader.PropertyToID("_PerlinNoiseScale");

	public static readonly int perlinNoisePowID = Shader.PropertyToID("_PerlinNoisePow");

	public static readonly int cameraViewMatrixID = Shader.PropertyToID("_CameraViewMatrix");

	public static readonly int depthTextureSizeID = Shader.PropertyToID("_DepthTextureSize");

	public static readonly int depthViewProjectionMatrixID = Shader.PropertyToID("_DepthViewProjectionMatrix");

	public static readonly int enableDepthOcclusionID = Shader.PropertyToID("_EnableDepthOcclusion");

	public static readonly int gatOcclusionDepthTextureID = Shader.PropertyToID("_GAT_OcclusionDepthTexture");

	public static readonly int hfmOcclusionDepthTextureID = Shader.PropertyToID("_HFM_OcclusionDepthTexture");

	public static readonly int instanceIndicesID = Shader.PropertyToID("_InstanceIndices");

	public static readonly int manualRepulsionInsertionsID = Shader.PropertyToID("_ManualRepulsionInsertions");

	public static readonly int minDistanceToOccludeSqID = Shader.PropertyToID("_MinDistanceToOccludeSq");

	public static readonly int minFrustumCullDistSqID = Shader.PropertyToID("_MinFrustumCullDistSq");

	public static readonly int occlusionHeightOffsetID = Shader.PropertyToID("_OcclusionHeightOffset");

	public static readonly int setAnimationCommandCountID = Shader.PropertyToID("_SetAnimationCommandCount");

	public static readonly int setAnimationFilterOnlyWhenIdlingID = Shader.PropertyToID("_SetAnimationFilterOnlyWhenIdling");

	public static readonly int setAnimationMotionSetFilterMatchID = Shader.PropertyToID("_SetAnimationMotionSetFilterMatch");

	public static readonly int setAnimationFilterOnlyAnimationIndexID = Shader.PropertyToID("_SetAnimationFilterOnlyAnimationIndex");

	public static readonly int viewProjectionMatrixID = Shader.PropertyToID("_ViewProjectionMatrix");

	public static readonly int captureTexID = Shader.PropertyToID("_CaptureTex");

	public static readonly int captureColorID = Shader.PropertyToID("_CaptureColor");

	public static readonly int captureSTID = Shader.PropertyToID("_CaptureST");

	public static readonly int captureCutoffID = Shader.PropertyToID("_CaptureCutoff");

	public static readonly int VFXonSpawnID = Shader.PropertyToID("onSpawn");

	public static readonly int VFXpositionID = Shader.PropertyToID("position");
}
