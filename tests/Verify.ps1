param(
    [Parameter(Mandatory)][string]$Root,
    [Parameter(Mandatory)][string]$Plugin
)
$ErrorActionPreference = 'Stop'
[void][Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath (Join-Path $Root 'BepInEx\core\Mono.Cecil.dll')).Path)

# Inspect the compiled plugin and the game's IL2CPP wrappers without running either.
# Build.ps1 uses an optimized Roslyn build. Each local Hook call supplies a type
# token, method, prefix, postfix and a Type[] of the requested overload.
function Get-BayonetRegistrations($load) {
    $il = $load.Body.Instructions
    $first = 0
    for ($i = 0; $i -lt $il.Count; ++$i) {
        if ($il[$i].OpCode.Name -ne 'call' -or $il[$i].Operand.Name -cnotlike '<Load>g__Hook|*') { continue }
        $tokens = @($il[$first..($i-1)] | Where-Object { $_.OpCode.Name -eq 'ldtoken' })
        if (!$tokens.Count) { throw 'Missing Harmony target type' }
        $owner = $tokens[0].Operand.FullName
        $pos = $il.IndexOf($tokens[0])
        $names = $il[$pos+2]
        $before = $il[$pos+3]
        $after = $il[$pos+4]
        if ($before.OpCode.Name -notin 'ldstr','ldnull' -or $after.OpCode.Name -notin 'ldstr','ldnull') {
            throw "Unexpected patch arguments for $owner"
        }
        $parameters = ($tokens | Select-Object -Skip 1 | ForEach-Object { $_.Operand.FullName }) -join ','
        if ($names.OpCode.Name -eq 'ldstr') {
            $methods = @($names.Operand)
        } elseif ($owner -ceq 'VirtualGamepad' -and $names.OpCode.Name -like 'ldloc*') {
            # The three button names are a literal string[] immediately before the loop.
            $methods = @($il[$first..($pos-1)] | Where-Object { $_.OpCode.Name -eq 'ldstr' } | ForEach-Object Operand)
            if ($methods.Count -ne 3) { throw 'Expected three mapped input registrations' }
        } else { throw "Unsupported dynamic Harmony registration for $owner" }
        foreach ($method in $methods) {
            "${owner}::$method($parameters)|$($before.Operand)|$($after.Operand)"
        }
        $first = $i + 1
    }
}

function Assert-BayonetTarget($owner, $method, $parameters, $result, $prefix, $postfix) {
    $name = "${owner}::$method($parameters)"
    $matchesFound = @($api.GetType($owner).Methods | Where-Object { $_.FullName -ceq "$result $name" })
    if ($matchesFound.Count -ne 1 -or $matchesFound[0].IsStatic -ne ($method -ceq 'GetCameraRotationInput')) {
        throw "Incompatible game method $name"
    }
    $native = @($matchesFound[0].Body.Instructions | Where-Object {
        $_.OpCode.Name -ceq 'ldsfld' -and $_.Operand.Name -clike "NativeMethodInfoPtr_${method}_*"
    })
    if ($native.Count -ne 1) { throw "No unique IL2CPP method pointer for $name" }
    if ($registrations -cnotcontains "$name|$prefix|$postfix") { throw "Incorrect registration for $name" }
}

function Assert-BayonetHandler($name, $result, $parameters, $names) {
    $callback = @($bridge.Methods | Where-Object Name -CEQ $name)
    if ($callback.Count -ne 1 -or !$callback[0].IsStatic -or
        $callback[0].FullName -cne "$result ER2BayonetCharge.Charge::$name($parameters)" -or
        ($callback[0].Parameters.Name -join ',') -cne $names) {
        throw "Incompatible Harmony callback $name"
    }
}

$reader = [Mono.Cecil.ReaderParameters]::new()
$reader.InMemory = $true
$api = $null
$mod = [Mono.Cecil.ModuleDefinition]::ReadModule((Resolve-Path -LiteralPath $Plugin).Path, $reader)
try {
    $interop = Join-Path $Root 'BepInEx\interop\Assembly-CSharp.dll'
    $api = [Mono.Cecil.ModuleDefinition]::ReadModule((Resolve-Path -LiteralPath $interop).Path, $reader)
    $entry = $mod.GetType('ER2BayonetCharge.Plugin')
    $bridge = $mod.GetType('ER2BayonetCharge.Charge')
    $identity = $mod.Assembly.Name
    $attr = $entry.CustomAttributes | Where-Object { $_.AttributeType.FullName -ceq 'BepInEx.BepInPlugin' }
    $game = $entry.CustomAttributes | Where-Object { $_.AttributeType.FullName -ceq 'BepInEx.BepInProcess' }
    if ($identity.Name -cne 'ER2BayonetCharge' -or $identity.Version.ToString() -cne '0.6.10.0' -or
        $entry.BaseType.FullName -cne 'BepInEx.Unity.IL2CPP.BasePlugin' -or
        ($attr.ConstructorArguments.Value -join '|') -cne 'er2.bayonet.charge|Bayonet Charge|0.6.10' -or
        ($game.ConstructorArguments.Value -join '|') -cne 'Easy Red 2.exe') {
        throw 'Unexpected assembly or BepInEx identity'
    }
    $types = @($mod.GetTypes())
    $unexpected = $types.FullName | Where-Object {
        # Roslyn emits static data for the mapped interruption button array.
        $_ -cne '<Module>' -and $_ -cnotmatch '^<PrivateImplementationDetails>(/__StaticArrayInitTypeSize=\d+)?$' -and
            $_ -cnotmatch '^ER2BayonetCharge\.(Charge(/(TimingSlider|StrokeKey|StandingRig|StrokeArm|StrokeEdit|FpsGunBinding))?|ChargeState|Plugin|Phase|TipSweep|HitAudio|CorpseDriver|CorpsePose(/Bone)?)(/<>.*)?$'
    }
    if ($unexpected -or $mod.EntryPoint) { throw "Unexpected test or other types in plugin: $unexpected" }

    $load = $entry.Methods | Where-Object Name -CEQ 'Load'
    $registrations = @(Get-BayonetRegistrations $load)
    if ($registrations.Count -ne 20) { throw "Expected 20 Harmony registrations, found $($registrations.Count)" }
    Assert-BayonetTarget FPSGunManager LateUpdate '' System.Void '' AimFirstPerson
    Assert-BayonetTarget Soldier LateUpdate '' System.Void '' AimThirdPerson
    Assert-BayonetHandler AimFirstPerson System.Void FPSGunManager '__instance'
    Assert-BayonetHandler AimThirdPerson System.Void Soldier '__instance'
    $movement = 'UnityEngine.Vector3,SoldierPose,System.Boolean,System.Single'
    Assert-BayonetTarget PlayerController Update '' System.Void Before After
    Assert-BayonetTarget SettingsGUI_V2 Update '' System.Void '' GameplaySettings
    Assert-BayonetTarget SettingsGUI_V2 ClearContentPage '' System.Void ClearSettings ''
    Assert-BayonetTarget PlayerController OnDisable '' System.Void ControllerOff ''
    Assert-BayonetTarget PlayerController GetCameraRotationInput '' UnityEngine.Vector2 '' Steer
    Assert-BayonetTarget Soldier SlowDownMultiplier '' System.Single '' Boost
    Assert-BayonetTarget Soldier DecreaseStamina System.Int32 System.Void AllowStaminaCost ''
    Assert-BayonetTarget Soldier MoveFPS $movement System.Void Move ''
    Assert-BayonetTarget Soldier Move $movement System.Void Move ''
    Assert-BayonetTarget Soldier SetGunTriggerPressed System.Boolean System.Void Trigger ''
    Assert-BayonetTarget Soldier Melee '' System.Void Melee ''
    Assert-BayonetTarget Soldier SayClip 'UnityEngine.AudioClip,System.Boolean' System.Void AllowVoiceChange ''
    Assert-BayonetTarget Soldier StopTalking '' System.Void AllowVoiceChange ''
    Assert-BayonetTarget FPSGunManager CalculateKeyframes 'BakedAnimationData,System.Single,System.Single' System.Void FirstPersonPose ''
    Assert-BayonetTarget VirtualGamepad GetAxis ControllerAxis System.Double '' Forward
    foreach ($action in 'GetButtonDown','GetButton','GetButtonUpNotHeld') {
        Assert-BayonetTarget VirtualGamepad $action 'GameInput,StickPressCondition' System.Boolean '' Button
    }
    foreach ($handler in 'Before','After','ControllerOff') {
        Assert-BayonetHandler $handler System.Void PlayerController '__instance'
    }
    Assert-BayonetHandler Steer System.Void 'UnityEngine.Vector2&' '__result'
    Assert-BayonetHandler GameplaySettings System.Void SettingsGUI_V2 '__instance'
    Assert-BayonetHandler ClearSettings System.Void SettingsGUI_V2 '__instance'
    Assert-BayonetHandler Boost System.Void 'Soldier,System.Single&' '__instance,__result'
    Assert-BayonetHandler AllowStaminaCost System.Boolean 'Soldier,System.Int32' '__instance,__0'
    Assert-BayonetHandler Move System.Void 'Soldier,UnityEngine.Vector3&,System.Boolean&' '__instance,__0,__2'
    Assert-BayonetHandler Trigger System.Boolean 'Soldier,System.Boolean' '__instance,__0'
    Assert-BayonetHandler Melee System.Boolean Soldier '__instance'
    Assert-BayonetHandler AllowVoiceChange System.Boolean Soldier '__instance'
    Assert-BayonetHandler FirstPersonPose System.Void 'FPSGunManager,BakedAnimationData&' '__instance,__0'
    Assert-BayonetHandler Forward System.Void 'ControllerAxis,System.Double&' '__0,__result'
    Assert-BayonetHandler Button System.Void 'GameInput,System.Boolean&' '__0,__result'

    # Only Hook may apply a Harmony patch. The single stock Kill call is a
    # deliberate contact outcome. Never patch death or write game fields directly.
    $patches = 0
    $kills = 0
    $feedback = 0
    $withdrawalStarts = 0
    $poseStarts = 0
    $finalSteps = 0
    $dipWrites = @()
    $gunWrites = @()
    $bodyCalls = @(
        'CorpsePose/Bone.Hold.set_isKinematic','CorpsePose/Bone.Hold.set_detectCollisions',
        'CorpsePose.Pose.MovePosition','CorpsePose.Pose.MoveRotation',
        'CorpsePose.Release.set_detectCollisions','CorpsePose.Release.set_isKinematic','CorpsePose.Release.WakeUp',
        'CorpsePose.TransferMomentum.set_velocity'
    )
    $observedBodyCalls = @()
    $fpsSeeks = 0
    $fpsPositions = 0
    $fpsRotations = 0
    $fpsPlays = 0
    $tpsFades = 0
    $voiceCalls = 0
    $shoutGains = 0
    $hitEffects = 0
    $hitLoads = 0
    $hitProbes = 0
    $hitType = $mod.GetType('ER2BayonetCharge.HitAudio')
    $gainMethod = $hitType.Methods | Where-Object Name -ceq 'GainFor'
    $gainIL = $gainMethod.Body.Instructions
    $gainValues = @($gainIL | Where-Object { $_.OpCode.Name -ceq 'ldc.r4' } | ForEach-Object Operand)
    if ($gainValues.Count -ne 2 -or $gainValues -notcontains [single]1.2 -or
        $gainValues -notcontains [single]1.5 -or $gainIL.Operand -cnotcontains 'impact_body_2') {
        throw 'Expected 1.2x for Body impact 2 and 1.5x for the other sounds'
    }
    $soundsTable = @($hitType.Methods | Where-Object Name -ceq '.cctor' | ForEach-Object {
        $_.Body.Instructions | Where-Object { $_.OpCode.Name -eq 'ldstr' } | ForEach-Object Operand
    })
    $sounds = Join-Path $Root 'Easy Red 2_Data\StreamingAssets\CorvoBundles\er2sounds.manifest'
    foreach ($asset in @('melee_sound_hit1','impact_body_1','impact_body_2','impact_body_3','foley_bodyimpact2')) {
        if ($soundsTable -cnotcontains $asset -or !(Select-String -LiteralPath $sounds -Pattern "/$asset\.(ogg|wav)\s*$" -Quiet)) {
            throw "Impact missing from sound table or game sound manifest: $asset"
        }
    }
    $chargeVoice = ($api.GetType('VoiceManager/VoiceClip').Fields | Where-Object Name -CEQ 'charge').Constant
    $hitPointType = 'Il2CppSystem.Nullable`1<UnityEngine.Vector3>'
    foreach ($method in $types.Methods) {
        if (!$method.HasBody) { continue }
        foreach ($op in $method.Body.Instructions) {
            if ($op.Operand -isnot [Mono.Cecil.MemberReference]) { continue }
            $member = $op.Operand
            if ($member.DeclaringType.FullName -ceq 'UnityEngine.CharacterController' -and $member.Name -ceq 'Move') {
                if ($method.DeclaringType -ne $bridge -or $method.Name -cne 'AdvanceFinalStep' -or
                    $member.FullName -cne 'UnityEngine.CollisionFlags UnityEngine.CharacterController::Move(UnityEngine.Vector3)') {
                    throw "Unexpected collision controller move: $($method.FullName)"
                }
                ++$finalSteps
            }
            if ($member.DeclaringType.FullName -ceq 'UnityEngine.Transform' -and
                $member.Name -cin 'set_position','set_rotation','set_localPosition','set_localRotation') {
                $valid = ($method.Name -ceq 'AimAtChest' -and $member.Name -cin 'set_rotation','set_position') -or
                    ($method.Name -cin 'RenderImpactDip','RestoreImpactDip' -and $member.Name -ceq 'set_localRotation') -or
                    ($method.Name -ceq 'DrawFpsGun' -and $member.Name -cin 'set_rotation','set_position') -or
                    ($method.Name -ceq 'RestoreFpsGun' -and $member.Name -cin 'set_localRotation','set_localPosition') -or
                    ($method.Name -ceq 'SetStrokePose' -and $member.Name -cin 'set_rotation','set_position') -or
                    ($method.Name -cin 'RestoreFinisherAim','RestoreStrokePose' -and $member.Name -cin 'set_localPosition','set_localRotation')
                if (!$valid -or $method.DeclaringType -ne $bridge) { throw "Unexpected rig write in $($method.FullName)" }
                if ($method.Name -cin 'RenderImpactDip','RestoreImpactDip') { $dipWrites += $method.Name }
                if ($method.Name -cin 'DrawFpsGun','RestoreFpsGun') { $gunWrites += $member.Name }
            }
            if ($member.DeclaringType -eq $bridge -and $member.Name -ceq 'BeginCorpse') {
                if ($method.DeclaringType -ne $bridge -or $method.Name -cne 'After' -or $kills -ne 1) {
                    throw 'Corpse control must follow the single native contact kill'
                }
                ++$poseStarts
            }
            if ($member.DeclaringType.FullName -ceq 'UnityEngine.Rigidbody' -and $member.Name -cnotlike 'get_*') {
                $site = "$($method.DeclaringType.FullName).$($method.Name).$($member.Name)"
                $observedBodyCalls += $site -creplace '^ER2BayonetCharge\.',''
            }
            if ($method.DeclaringType.FullName -clike 'ER2BayonetCharge.Corpse*' -and
                $member.DeclaringType.FullName -in 'UnityEngine.Transform','UnityEngine.Animator' -and
                ($member.Name -like 'set_*' -or $member.Name -in 'Play','CrossFade','Rotate','Translate')) {
                throw "Unexpected corpse transform or animator write: $($member.FullName)"
            }
            if ($member.DeclaringType -eq $bridge -and $member.Name -ceq 'StartWithdrawal') {
                if ($method.Name -cne 'After' -or $kills -ne 1) { throw 'Unexpected withdrawal entry' }
                ++$withdrawalStarts
            }
            if ($member.DeclaringType.FullName -ceq 'UnityEngine.Animator' -and $member.Name -ceq 'CrossFadeInFixedTime') {
                if ($method.Name -notin 'StartThirdPersonWithdrawal','ReleaseWithdrawal') {
                    throw 'Unexpected full body transition'
                }
                ++$tpsFades
            }
            if ($member.DeclaringType.FullName -ceq 'HarmonyLib.Harmony' -and $member.Name -like 'Patch*') {
                if ($member.Name -cne 'Patch' -or $method.Name -cnotlike '<Load>g__Hook|*') {
                    throw "Unexpected patch in $($method.FullName)"
                }
                ++$patches
            }
            if ($member.DeclaringType.Scope.Name -ceq 'UnityEngine.AudioModule') {
                if ($method.DeclaringType.FullName -like 'ER2BayonetCharge.HitAudio*') {
                    if ($member.Name -ceq 'PlayOneShot') {
                        if ($method.DeclaringType -ne $hitType -or $method.Name -cne 'Play' -or
                            $member.FullName -cne 'System.Void UnityEngine.AudioSource::PlayOneShot(UnityEngine.AudioClip,System.Single)' -or
                            $method.Body.Instructions.Operand -notcontains $gainMethod) {
                            throw 'Impact must use per-clip gain on its own audio source'
                        }
                        ++$hitEffects
                    } elseif ($member.Name -ceq 'GetOutputData') {
                        if ($method.Name -cne 'Tick' -or $member.DeclaringType.FullName -cne 'UnityEngine.AudioSource') {
                            throw 'Monitor impact source only'
                        }
                        ++$hitProbes
                    } elseif ($member.Name -like 'set_*') {
                        if ($member.DeclaringType.FullName -cne 'UnityEngine.AudioSource' -or $method.Name -cne 'Play' -or
                            $member.Name -notin 'set_spatialBlend','set_priority','set_dopplerLevel','set_loop','set_playOnAwake','set_volume') {
                            throw "Unexpected hit audio write $($member.FullName)"
                        }
                    } elseif ($member.Name -notlike 'get_*' -and $member.Name -cne 'LoadAudioData') {
                        throw "Unexpected hit audio call $($member.FullName)"
                    }
                    continue
                }
                $guardRead = $method.Name -ceq 'ShoutPlaying' -and
                    ($member.Name -in 'get_clip','get_isPlaying','get_mute','get_volume','get_dspTime' -or
                     $member.FullName -ceq 'System.Void UnityEngine.AudioSource::Stop()')
                if ($member.Name -like 'set_*' -or $method.DeclaringType -ne $bridge -or
                    ($method.Name -cne 'BoostShout' -and !$guardRead)) { throw "Unexpected audio operation: $($member.FullName)" }
                if ($member.Name -ceq 'PlayOneShot') {
                    if ($member.FullName -cne 'System.Void UnityEngine.AudioSource::PlayOneShot(UnityEngine.AudioClip,System.Single)' -or
                        $op.Previous.OpCode.Name -cne 'ldc.r4' -or $op.Previous.Operand -ne [single]1.35) {
                        throw 'Expected a 1.35x per-clip charge gain'
                    }
                    ++$shoutGains
                }
            }
            if ($member.DeclaringType.Scope.Name -cne 'Assembly-CSharp') { continue }
            if ($member.Name -in 'Melee','PlayMeleeAnimation','MeleeDamageCR','Ragdolize','DecreaseStamina') {
                throw "Unexpected native melee, victim animation or stamina cost: $($member.FullName)"
            }
            if ($member.Name -ceq 'PlayOverrideAnimation') {
                if ($method.Name -cne 'StartFirstPersonWithdrawal' -or $member.DeclaringType.Name -cne 'FPSGunManager') {
                    throw 'Unexpected first-person override'
                }
                ++$fpsPlays
            }
            if ($member.Name -ceq 'LoadAndPlaySound') { throw 'Old shared hit sound path present' }
            if ($member.Name -ceq 'LoadAsync') {
                $strings = @($method.Body.Instructions | Where-Object { $_.OpCode.Name -eq 'ldstr' } | ForEach-Object Operand)
                if ($member.DeclaringType.FullName -cne 'ItemsDatabase' -or $method.DeclaringType -ne $hitType -or
                    $method.Name -cne 'Prepare' -or $strings -cnotcontains 'er2sounds') {
                    throw 'Expected a preload of the stock melee hit from er2sounds'
                }
                ++$hitLoads
            }
            if ($member.DeclaringType.Name -in 'Squad','InvokeOrder','SoldierAI','VoiceManager' -or
                $member.Name -match 'SyncSay|SayMulti|PlayOrderAnim|BlockSay|StopTalking|LockVoice|SendUnitsToCharge') {
                throw "Unexpected squad or voice control: $($member.FullName)"
            }
            if ($member.Name -ceq 'Say') {
                if ($member.FullName -cne 'System.Void Soldier::Say(VoiceManager/VoiceClip,System.Single,System.Int32,Il2CppSystem.Action`1<UnityEngine.AudioClip>)' -or
                    $method.DeclaringType -ne $bridge -or $method.Name -cne 'PlayChargeVoice' -or
                    $op.Previous.OpCode.Name -cnotlike 'ldloc*' -or $op.Previous.Previous.OpCode.Name -cne 'ldc.i4.m1' -or
                    $op.Previous.Previous.Previous.Operand -ne 0 -or
                    $op.Previous.Previous.Previous.Previous.Operand -ne $chargeVoice) {
                    throw 'Expected a native Charge voice request with no delay and automatic clip selection'
                }
                ++$voiceCalls
            }
            if ($method.DeclaringType -eq $bridge -and $op.OpCode.Name -ceq 'callvirt') {
                if ($member.FullName -ceq 'System.Void AnimationOverrideLayer::set_startTime(System.Single)' -and
                    $method.Name -ceq 'SeekWithdrawal') { ++$fpsSeeks; continue }
                if ($member.FullName -ceq 'System.Void AnimationOverrideLayer::set_pos_weight(UnityEngine.Vector3)' -and
                    $method.Name -ceq 'SeekWithdrawal') { ++$fpsPositions; continue }
                if ($member.FullName -ceq 'System.Void AnimationOverrideLayer::set_rot_weight(UnityEngine.Vector3)' -and
                    $method.Name -ceq 'SeekWithdrawal') { ++$fpsRotations; continue }
                if ($member.FullName -ceq 'System.Void HandheldItem/HandHeldAnims::set_IKWhenSprinting(System.Boolean)' -and
                    $method.Name -ceq 'ApplySupportGrip' -and $op.Previous.OpCode.Name -ceq 'ldc.i4.1') { continue }
                if ($member.FullName -ceq 'System.Void HandheldItem::set_tpsAnims(HandheldItem/HandHeldAnims)' -and
                    $method.Name -in 'ApplySupportGrip','RestoreSupportGrip') { continue }
            }
            if ($member.FullName -ceq 'System.Void PlayerController::set_pose(SoldierPose)' -and
                $method.DeclaringType -eq $bridge -and $method.Name -ceq 'StandForCharge' -and
                $op.OpCode.Name -in 'call','callvirt') { continue }
            if ($op.OpCode.Name -in 'stfld','stsfld','ldflda','ldsflda' -or $member.Name -like 'set_*') {
                throw "Direct game write or field address: $($member.FullName)"
            }
            if ($member.FullName -ceq 'System.Void Creature::Kill()' -and
                $method.DeclaringType -eq $bridge -and $method.Name -ceq 'After') { ++$kills; continue }
            if ($member.DeclaringType.FullName -ceq 'DamageFeedback' -and $member.Name -ceq 'OnSoldierHit') {
                # The optional argument defaults to a null IL2CPP wrapper. Require
                # an inline value constructor as the final argument to the call.
                $point = $op.Previous
                if ($method.DeclaringType -ne $bridge -or $method.Name -cne 'ReportContact' -or
                    $member.FullName -cne "System.Void DamageFeedback::OnSoldierHit(Soldier,Soldier,$hitPointType)" -or
                    $op.OpCode.Name -cne 'call' -or $point.OpCode.Name -cne 'newobj' -or
                    $point.Operand.DeclaringType.FullName -cne $hitPointType -or
                    $point.Operand.Parameters.Count -ne 1 -or $point.Operand.Parameters[0].ParameterType.FullName -ceq 'System.IntPtr') {
                    throw 'Expected ReportContact to pass an explicit IL2CPP nullable hit point to OnSoldierHit'
                }
                ++$feedback
            }
            if ($member.DeclaringType.Name -match 'Statistics' -or
                ($member.Name -notlike 'get_*' -and $member.Name -match 'Health|Bleed|Injur|Damage|Kill|Death|Revive|Heal|Wound')) {
                throw "Unexpected health or statistics operation: $($member.FullName)"
            }
        }
    }
    if ($patches -ne 1 -or $kills -ne 1) { throw 'Expected a single patch helper and a single native contact kill site' }
    if ($poseStarts -ne 1 -or (Compare-Object -CaseSensitive $bodyCalls $observedBodyCalls)) {
        throw "Unexpected corpse pose entry or physics writes: $observedBodyCalls"
    }
    if ($feedback -ne 1) { throw 'Expected a single native contact feedback call' }
    if ($finalSteps -ne 1 -or (Compare-Object -CaseSensitive @('RenderImpactDip','RestoreImpactDip') $dipWrites)) {
        throw 'Expected a single collision-resolved step site and paired camera pitch writes'
    }
    if (Compare-Object -CaseSensitive @('set_position','set_rotation','set_localPosition','set_localRotation') $gunWrites) {
        throw 'Expected a single paired render and restore for the FPS gun'
    }
    if ($withdrawalStarts -ne 1 -or $fpsPlays -ne 1 -or $fpsSeeks -ne 1 -or $tpsFades -ne 2 -or
        $fpsPositions -ne 1 -or $fpsRotations -ne 1) {
        throw 'Expected one post-kill entry, a single FPS overlay with time and blend weights, and TPS entry and return'
    }
    if ($hitEffects -ne 1 -or $hitLoads -ne 1 -or $hitProbes -ne 1) { throw 'Expected one impact preload, playback and source probe' }
    if ($voiceCalls -ne 1 -or $shoutGains -ne 1) { throw 'Expected one native speech request and one per-clip gain site' }
    $refs = @($mod.GetMemberReferences() | Where-Object { $_.DeclaringType.Scope.Name -ceq 'Assembly-CSharp' })
    foreach ($ref in $refs) {
        $type = $api.GetType($ref.DeclaringType.FullName)
        if (!$type -or ($type.Methods.FullName -cnotcontains $ref.FullName -and $type.Fields.FullName -cnotcontains $ref.FullName)) {
            throw "Game member missing or changed: $($ref.FullName)"
        }
    }
    Write-Output "Verified plugin identity, production types, 20 native Harmony targets, 17 callbacks, $($refs.Count) game references, scoped finisher pose and physics writes, Gameplay sliders, charge sprint guard, no added stamina costs, Body impact 2 at 1.2x, protected Charge speech without squad orders, explicit hit point and no direct health, injury or statistics writes."
}
finally {
    if ($api) { $api.Dispose() }
    $mod.Dispose()
}
