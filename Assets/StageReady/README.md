# Stage Ready – Environment Assignment

VR public-speaking trainer for Meta Quest 2 (Unity 6000.6.6f1, URP 17.6, XR Interaction Toolkit 3.6.1, OpenXR + Meta OpenXR).
The project started from Unity's **VR template**. Its XR Origin rig is reused in both scenes and was not modified.

| Scene | Path | Build index |
|---|---|---|
| Conference Hall (main) | `Assets/StageReady/Scenes/ConferenceHall.unity` | 0 |
| Board Room | `Assets/StageReady/Scenes/BoardRoom.unity` | 1 |

## Hierarchy (both scenes)

```
Environment_ConferenceHall / Environment_BoardRoom
  01_Background     skybox marker, windows / glass wall, low-poly city skyline (layer "Outdoor")
  02_Contextual     shell (walls, ceiling, floors), stage, seating, curtains, trusses, PA speakers, backstage room,
                    table dressing, combined audience legs
  03_Fundamental    podium, plants, floor monitors, confidence monitor, railings, tech desk, camera tripod,
                    couch, road cases, chairs, props table, board table, cabinet, coffee machine
  04_Interactables  clicker, laser pointer, cue cards, water bottles, handheld mic (hall) /
                    clicker, coffee cups, water glasses (board room)
  05_Lighting       directional sun, point house/ceiling lights, spotlights, LightingCue
  06_Movers         moving-head lights, camera dolly, filming drone, seated audience / board members, helicopter
  07_Audio          3D audio sources (crowd, hush, applause, AC hum, cue chime, typing, murmur)
  08_Effects        animated LED screens + SlideCarousel, haze / dust / steam particles, sun shafts
  XR_Start          the template's XR Origin (XR Rig) + EventSystem + Hands Permissions Manager
```

Conference hall coordinates: the origin is the middle of the stage front edge at audience floor level. +Z points toward the audience. The user starts on the yellow disc backstage at (2, 1.1, -10.3), facing the stage door.

## Runtime scripts (`Assets/StageReady/Scripts`)

| Script | What it does | Main Inspector settings |
|---|---|---|
| `MovingHeadLight` | Pans the yoke and tilts the head of a stage light with Perlin noise or sine motion. It can also cycle the beam colour. | Pan Pivot, Tilt Pivot, Spot Light, Beam Renderer, Mode, Pan/Tilt Range, Pan/Tilt Center, Speed, Phase Offset, Cycle Colour, Colour Cycle gradient, Beam Brightness |
| `WaypointMover` | Moves an object through waypoints at a constant speed. It can face the travel direction or look at a target. | Waypoints, Loop Mode (Loop / PingPong / Once), Speed, Pause At Waypoint, Face Direction, Yaw Only, Turn Speed, Look At Target, Look At Part, Bob Amplitude/Frequency |
| `SlideCarousel` | Cycles slide textures on screens with a crossfade. `Next()` is wired to the clicker's trigger. | Slides, Screens, Seconds Per Slide, Crossfade Seconds, Manual Hold Seconds, shader property names |
| `AudienceIdle` | Small offset torso and head sways, with heads partly turning toward the speaker (the VR camera). | Torso Sway Degrees, Head Degrees, Speed, Attention Target, Attention, Max Head Yaw/Pitch |
| `LightingCue` | When the speaker reaches the podium: the house lights dim, the stage lights come up, the crowd murmur settles and a hush plays. | Trigger Point, Trigger Radius, House Lights + Dim Factor, Stage Lights + Boost Factor, Fade Seconds, Crowd Murmur sources + Volume Factor, Hush/Applause sources, On Cue event |
| `CueLight` | Backstage cue light: steady red on standby, then blinking green plus a chime when you walk up to it. | Lamp, Bulb, Standby/Go colours, Blink Rate, Trigger Radius, Chime, Chime Cooldown |
| `LaserPointer` | The trigger toggles a red beam and dot (raycast). | Tip, Beam, Dot, Max Distance, Hit Layers |
| `Spinner` | Spins drone and helicopter rotors. | Local Axis, Degrees Per Second |
| `AudioRandomStart` | Starts looping audio at a random point so the crowd sources don't play in sync. | Play On Start, Pitch Jitter |

Shaders (`Assets/StageReady/Shaders`, hand-written URP HLSL, VR single-pass-instanced safe):

- `StageReady/LEDScreen`: animated LED wall with scrolling scanlines, a refresh bar, shimmer, a distance-faded pixel grid and slide crossfade.
- `StageReady/AdditiveBeam`: soft light cones and sun shafts.
- `StageReady/HazeParticle`: haze, dust and steam particles.
- `StageReady/Glass`: window glass.

These are written as code rather than Shader Graph, so the builder can create and version them. They work in URP just like a Shader Graph would.

## How to rebuild

- **From the menu:** **Stage Ready > Build Conference Hall** or **Stage Ready > Build Board Room**. Each builds the scene, saves it, and renders check shots into `<project>/StageReadyScreenshots/`. Other menu items:
  - **Capture Check Screenshots**
  - **Verify Current Scene**, which prints a rubric report
  - **Back Up Project (zip)**
- **Without clicking:** put a text file named `StageReady.build-request` in the project root. `StageReadyBridge` polls for it about once a second and writes `StageReady.build-result.txt`. Example line: `call StageReady.EditorTools.ConferenceHallBuilder.BuildAndCapture`.
- **Rebuilding replaces the scene and `Assets/StageReady/Generated/*_Meshes.asset`.** If you edit a scene by hand, keep a copy or stop using the builder for it.
- **The built scenes don't depend on the builder scripts.** Everything is saved as normal GameObjects, materials (`Assets/StageReady/Materials`) and meshes (`Assets/StageReady/Generated`).
- **The builder changed one project setting.** The template's *Performance URP Config* (used by Quest/Android and the editor) had Additional Lights turned off, so it was set to Per Pixel with 4 lights per object. It also added a layer named `Outdoor`.

## Asset sources and licences

| Asset | Source | Licence |
|---|---|---|
| All textures in `Textures/` (wood, carpet, plaster, curtains, building fronts, signs, cue cards, logos) and all slides in `Slides/` | Generated procedurally by `SourceGenerators~/gen_textures.py` (Python/PIL), written with Claude | Original work, free to use. The text on the images uses the Inter font (SIL Open Font License 1.1). |
| All audio in `Audio/` (crowd murmur, hush, applause, cue chime, AC hum, typing, board room murmur, drone hum) | Synthesised by `SourceGenerators~/gen_audio.py` (numpy/scipy) | Original placeholders, free to use |
| People palette (fallback low-poly people), all meshes in `Generated/` | Built by the editor scripts | Original |
| XR Origin rig, EventSystem, Hands Permissions Manager | Unity VR template | Unity Companion License |
| XR Interaction Simulator (`Assets/Samples/XR Interaction Toolkit`) | Unity XR Interaction Toolkit sample, for PC testing | Unity Companion License |
| Audience, board members and stage manager: `Characters/Rocketbox` | [Microsoft Rocketbox Avatar Library](https://github.com/microsoft/Microsoft-Rocketbox): 30 rigged adults (9 business, 21 casual) with scanned-quality faces and clothing. `SRRocketbox.cs` poses them (two-bone IK for legs and arms, spine lean, relaxed fingers, varied leg and hand positions) and bakes two seated poses each for the audience. Texture atlases were packed by Claude | MIT licence, (c) Microsoft Corporation |
| whisper.unity speech recognition (`Packages/com.whisper.unity`) and Whisper base.en model (`StreamingAssets/Whisper`) | [Macoron/whisper.unity](https://github.com/Macoron/whisper.unity), OpenAI Whisper weights via ggerganov/whisper.cpp | MIT |
| Local language model | [Ollama](https://ollama.com) (MIT) running Qwen2.5-3B-Instruct | Ollama: MIT. Qwen2.5-3B: Qwen Research License (non-commercial use; fine for coursework) |
| Earlier people (used only if `Characters/Rocketbox` is missing): `Characters/Sam` | "Sam", a MakeHuman 1.2 character you downloaded (`sam.zip`). 30 variants with different face shapes, skin tones, beards, hair, eyes and outfits, made by `SRSamCrowd.cs` and `SourceGenerators~/sam/gen_sam_variants.py` | MakeHuman assets are CC0 1.0 (public domain). The MakeHuman logo is removed from the T-shirt. |
| Scanned PBR materials in `Textures/PBR/` (WoodFloor064, Carpet016, Carpet012, Fabric026, Fabric030, PaintedPlaster017, Plaster001, Plaster004, Concrete047A, Wood066, Wood051, Wood049, Leather026, Metal032, OfficeCeiling001) | [ambientCG](https://ambientcg.com), 1K JPG sets. Roughness/AO/metal were packed into one mask texture (`*_MAOS.png`) by Claude | CC0 1.0 (public domain) |
| Furniture and props in `Models/` (potted_plant_02, potted_plant_04, modern_arm_chair_01, modern_coffee_table_01, modern_wooden_cabinet, steel_frame_shelves_01, stationery_supplies, ceramic_vase_03, clipboard) | [Poly Haven](https://polyhaven.com/models), 1K FBX | CC0 1.0 (public domain) |
| Sky HDRIs in `Textures/HDRI/` (`the_sky_is_on_fire_2k.hdr` for the hall, `canary_wharf_2k.hdr` for the board room) | [Poly Haven](https://polyhaven.com/hdris) | CC0 1.0 (public domain) |
| Artwork canvases `Textures/T_Art_1-3.jpg` | Generated with Python (PIL) by Claude | Original |
| `public_speaking_vr_kit` | Not found on this computer, so none of its assets are used | n/a |

## Realism pass (lighting, materials, props)

Both builders finish with a "realism pass" (`ConferenceHallBuilder.Realism.cs`, `BoardRoomBuilder.Realism.cs`, helpers in `SRLook.cs`, `SRPBR.cs`, `SRProps.cs`):

- **Materials:** every builder material listed in `SRPBR.Table` gets a scanned colour map, normal map and a roughness/AO mask, so wood shows grain, carpet and fabric show weave, and plaster has relief.
- **Baked global illumination:** lights are sorted automatically. Lights a script controls (the house lights that dim at the podium, the cue lamp, the sun) are *Mixed*; the moving heads stay *Realtime*; every other light is *Baked*, with soft shadows. Bounce light and ambient occlusion are stored in lightmaps (Progressive GPU, settings in `Settings/LS_*.lighting`). Glass, light beams and the distant city do not take part in the bake.
- **Light probes and reflection probes:** probe grids cover the seating, stage, backstage, board room and corridor, so the audience, board members and handheld props match the baked light. Box-projected reflection probes give believable reflections on the stage floor, table and metal.
- **Sky:** a real HDRI sky (sunset over a city for the hall, a daytime city for the board room) lights the scene and shows through the windows behind the modelled skyline.
- **Post-processing:** a global Volume per scene (`Settings/PP_*.asset`) adds neutral tonemapping, gentle bloom on lamps and screens, a slight colour grade and a soft vignette. It is enabled on the XR rig's camera.
- **Props and detail:** scanned plants, green-room armchairs and coffee table, shelving, a clipboard, a credenza with a vase and succulent, stationery on the board table, skirting boards, framed abstract artwork, and new theatre seats with rounded cushions, moulded back shells and wooden armrests.
- **Rebuilding:** **Stage Ready > Build** (or the bridge call `...BuildBakeCapture`) rebuilds, bakes and captures. Baking takes about 1 minute (hall) and 2–3 minutes (board room) on this PC.
- **Quest 2 cost:** baked lights are free at run time, so the board room now has just one live light (the sun). Post-processing costs a little GPU time on Quest; if the frame rate drops, untick the Volume's Bloom and Vignette or disable the `PostProcessing_GlobalVolume` object.

## XR setup: Meta XR Core SDK, teleport and smooth locomotion

- **Meta XR Core SDK** (`com.meta.xr.sdk.core` 209.0.0) is installed from Meta's package registry (`https://npm.developer.oculus.com`, added under Project Settings > Package Manager). The **Meta XR Feature** set is enabled in OpenXR for Android (Quest) and Windows. The Meta Project Setup Tool (Project Settings > Meta XR) shows no required fixes: Stereo Rendering Instancing is on and the Android entry point is set to GameActivity.
- **The rig is unchanged:** both scenes keep the VR template's XR Origin (XR Interaction Toolkit), which runs on the same OpenXR / Meta setup.
- **Teleportation (free):** aim the **right thumbstick** forward, point at any floor, and release. Every walkable floor is a Teleportation Area: stage, aisles and seating risers, backstage, the board room and the corridor.
- **Smooth locomotion:** push the **left thumbstick** to glide (2.5 m/s, gravity on, strafing allowed). The **right thumbstick** left/right turns.
- **On PC (XR Interaction Simulator):** W/A/S/D drives the left stick. The on-screen panel lists the other keys.
- **If the simulator stops appearing:** installing the Meta SDK switched it off once. Run **Stage Ready > Enable XR Simulator** to switch it back on.
- **Test modes:** **Stage Ready > PC Test Mode** stops the editor starting OpenXR, which is useful if Meta Horizon Link is open without a headset. **Stage Ready > Headset Test Mode** turns it back on for Quest Link testing.

## Intelligent board members (local AI follow-up questions)

The nine board members listen to your pitch and ask their own questions about what you actually said. Everything runs on this PC with no cloud service:

| Part | What it does | Runs on |
|---|---|---|
| `SpeechToText.cs` | Listens to the headset microphone (over Quest Link), detects when you start and stop talking, and turns each sentence into text | Whisper base.en through the whisper.unity package (MIT) |
| `BoardroomQA.cs` | Decides when a member asks, writes the question from your words and that member's job, judges your answer, and asks a follow-up question if the answer was vague or had no evidence. Otherwise the member acknowledges the answer | Ollama with the `qwen2.5:3b` model on `127.0.0.1:11434` |
| `WindowsTTS.cs` | Speaks the question from the member's seat (3D sound), with a caption above their head | Windows' built-in voices |
| `BoardMemberPersona.cs` | Name, job, priorities and manner of each member (CFO, CTO, Marketing, COO, Legal & Risk, Sales, People, Strategy, CEO) | |

**How a session works:** speak normally. After you have said about 70 words, a member may interrupt with a question about something you said. They do this at most every 45 seconds, and not in the first 35 seconds. Press **A** on the right controller, or **Enter** in the editor, to invite a question at any time. Press it again to say you have finished answering. Say "any questions?" or "thank you for listening" to start the Q&A. Four members ask in turn, the CEO asks the last, deciding question, then closes the meeting. A small panel below your view shows whether you are being heard and what was understood.

All the timings above can be changed on the **BoardroomQA_LocalAI** object, under 04_Interactables. If Ollama isn't running, the scene tries to start it. If that fails, members ask role-based questions from a built-in question bank instead.

**Setup (once):** Stage Ready > AI: Install local AI (Ollama + Whisper). Then use Stage Ready > AI: Status to check. Play with the headset over Quest Link, because the AI runs on the PC, not on a stand-alone Quest build.

## Quest APK (stand-alone headset)

`SRBuildApk.BuildDemo()` builds **`<project>/Builds/StageReady.apk`** (app id `com.stageready.app`, name "Stage Ready"). It holds **both scenes**: the app starts in the Conference Hall (backstage), and **Y** on the left controller fades over to the Board Room and back.

| On the headset | Control |
|---|---|
| Smooth locomotion | Left stick (2.5 m/s, strafing, gravity) |
| Teleport (free, onto any floor, stage, row or step) | Right stick forward, aim the arc, release |
| Turn | Right stick left/right (45° snap) |
| Switch scene (Hall ↔ Board Room) | **Y** (left controller) |
| Show/hide the controls card | **X** (left controller). The card also appears for 25 s when a scene starts |

**For comfort on the Quest 2,** the headset build uses fixed foveated rendering and turns off full-screen post effects. If the frame rate drops below the display rate, it hides the audience members furthest from you, 20 at a time and never fewer than 90 in total.

**Install:** connect the Quest by USB with developer mode on, open Meta Quest Developer Hub and drag `StageReady.apk` onto the device. Alternatively, run `SRBuildApk.InstallOnHeadset()`. Open it on the headset from Library > Unknown Sources.

The AI board members only work on the PC, in the editor or over Quest Link. They are switched off in the APK, and the APK doesn't include the speech model or microphone access.

## Testing on the PC (no headset)

The XR Interaction Toolkit's **XR Interaction Simulator** sample is imported and switched on for Play mode in the editor only. Open a scene and press **Play**, then use the keyboard and mouse. The on-screen panel lists the controls. To turn it off, untick *Use XR Interaction Simulator in scenes* in Project Settings > XR Plug-in Management > XR Interaction Toolkit. Builds for the headset never include it.

## Quest 2 notes and remaining XR setup

- **People:** each Rocketbox person is about 9k triangles up close (body ~5.3k, head ~3.6k). Unity 6.6's Mesh LOD stores lighter levels automatically, so the 205 audience members further away use far fewer triangles. Rebuilding re-poses everyone.
- **Draw calls and batching:**
  - The 540 seats are combined into 30 row meshes (only 2 unique meshes).
  - The audience shares one palette material with GPU instancing enabled, plus URP's SRP Batcher.
  - All static geometry is marked Static.
- **Textures and particles:** textures are 1024 px or smaller. Particles are capped at 50 (haze), 80 (dust) and 14 (steam).
- **Real-time lights:** the hall has 24 (6 of them moving heads). There are no extra shadow-casting lights. The sun only lights the outdoor skyline, so it doesn't flood the interior.
- **If the frame rate is low on the headset:**
  - lower the audience count (`count >= 205` in `ConferenceHallBuilder.Seating.cs`), or
  - disable `AudienceIdle`, or
  - bake the static lights (set the house lights to *Baked*, then Window > Rendering > Lighting > Generate).
- **Still to do for the headset, following your class instructions:**
  - File > Build Profiles > switch to **Android**.
  - In **XR Plug-in Management**, enable **OpenXR** for Android with the **Meta Quest** feature group.
  - For Quest Link testing in the editor, enable OpenXR for Windows as well.
