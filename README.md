# Stage Ready

Stage Ready is a VR app for practising public speaking. You put on a Quest headset, walk out from backstage onto a conference hall stage in front of a couple of hundred people, and give your talk. Or you walk down a corridor into a board room and pitch to nine executives who listen to what you say and then question you on it.

I built it in Unity for Meta Quest 2. The speaking parts (speech recognition and the AI questions) run locally on the PC, so nothing you say leaves your machine.

![The conference hall stage, seen from the audience](docs/screenshots/hall-stage.jpg)

## What's in it

There are two practice scenes and a main menu.

**Conference hall.** You start backstage next to a cue light. When you walk up, it turns green and chimes, and you head out to the podium. Press START SHOW and a 3-2-1 countdown runs on the presenter display. Then the house lights dim, the stage lights come up and the crowd goes quiet. Your slides play on the LED walls behind you. When you say "any questions?", people in the audience raise their hands, and you pick someone by pointing at them.

| Backstage, where you start | What you see from the podium |
| --- | --- |
| ![Backstage corridor with the stage manager by the stage door](docs/screenshots/hall-backstage.jpg) | ![View from the podium over the audience](docs/screenshots/hall-podium.jpg) |

**Board room.** You start in the corridor and walk in. Press START PITCH and talk. The board members are a CFO, a CTO, heads of marketing, operations, legal, sales and people, a strategy lead and a CEO. They follow what you're saying, and every so often one of them cuts in with a question about something you actually said. If your answer is vague, they push back. The CEO asks the last question and closes the meeting.

| The board, from where you stand | Up close |
| --- | --- |
| ![The board room table seen from the presenter's spot](docs/screenshots/boardroom.jpg) | ![Three board members at the table, two typing on laptops](docs/screenshots/boardroom-members.jpg) |

The audience isn't static. People sway a bit in their seats, look at you, glance at the slides and at each other. There's also a camera dolly on a track, a filming drone over the seats, moving-head stage lights, and haze in the light beams.

## Getting it running

You'll need **Unity 6000.6.6f1** (Unity 6.6) with Android build support if you want to put it on a headset.

1. Clone the repo and open the folder in Unity Hub. The first import takes a while, because Unity rebuilds the `Library` folder.
2. Open `Assets/StageReady/Scenes/MainMenu.unity`, or go straight to `ConferenceHall.unity` or `BoardRoom.unity`.
3. Press Play.

You don't need a headset to try it. In the editor, WASD walks, Q and E turn, M or Esc opens the menu and F2 switches between the two scenes.

### The AI parts

The Whisper speech model isn't in the repo, because at 141 MB it's over GitHub's file size limit. To get it, and to install Ollama with the Qwen2.5 3B model, run **Stage Ready > AI: Install local AI (Ollama + Whisper)** from the Unity menu bar. **Stage Ready > AI: Status** then tells you whether everything is in place. If Ollama isn't running, the board members fall back to a built-in question bank, so the scene still works. The questions just won't be about what you said.

The AI only works when the app runs on the PC, either in the editor or on the headset over Quest Link. The standalone Quest build leaves it out.

### Using your own slides

Put either a `.pptx` file or a folder of numbered slide images into the Slides folder:

- On Windows: `Documents\StageReady\Slides`. There's a helper at **Stage Ready > Slides > Add Slides for PC Play Mode**.
- On the Quest: use **Stage Ready > Slides > Send to Quest (USB)**.

The app draws PowerPoint files itself, so you don't need Office. If the folder is empty, some sample slides play instead. "Reload my slides" in the menu picks up changes without restarting.

## Controls on the headset

| Action | Control |
| --- | --- |
| Walk | Left stick (goes where you're looking) |
| Turn | Right stick left or right (45° snaps) |
| Teleport | Push the right stick up, aim the arc, let go |
| Menu | Menu button on the left controller |
| Start your talk / ask for a question | A, or the button at the podium |

You can't walk through walls, seats or people, and you can't step off the edge of the stage, so use the stairs.

## How the project is put together

Most of the scene content was generated with code rather than placed by hand. The editor scripts in `Assets/StageReady/Editor` build both scenes from scratch: the room shells, stage, seating, lighting, materials and the people's seated poses. **Stage Ready > Build Conference Hall** and **Build Board Room** rebuild a scene, bake the lighting and save it.

That has one catch. **A rebuild replaces the whole scene**, so anything you've changed by hand in the editor gets overwritten. If you start editing a scene by hand, keep a copy, or stop using the builder for that scene.

The rest of the project lives here:

- `Assets/StageReady/Scripts` has the runtime behaviour: movement, the session flow, lighting cues, the audience, the slide screens.
- `Assets/StageReady/Scripts/AI` has the speech-to-text, the board room and audience Q&A logic, and the voices.
- `Assets/StageReady/Shaders` has four hand-written URP shaders: the LED wall, the light beams, glass and haze.
- `Assets/StageReady/SourceGenerators~` has the Python scripts that generated the textures, slides and sound effects.

[Assets/StageReady/README.md](Assets/StageReady/README.md) goes into a lot more detail on each script, the lighting setup and Quest performance. One warning: its section on XR setup and locomotion describes an older setup. Movement is now handled by `SRLocomotion` on the `OVRCameraRig`, not by the XR Interaction Toolkit's teleport areas.

## Credits

The people are from Microsoft's [Rocketbox Avatar Library](https://github.com/microsoft/Microsoft-Rocketbox) (MIT). The furniture, plants and sky HDRIs are from [Poly Haven](https://polyhaven.com), and the scanned materials are from [ambientCG](https://ambientcg.com). Both sites are CC0. Speech recognition uses [whisper.unity](https://github.com/Macoron/whisper.unity) (MIT), and the questions come from [Ollama](https://ollama.com) running Qwen2.5-3B-Instruct. The Qwen model's licence only allows non-commercial use. The XR rig and the interaction simulator come from Unity's VR template and the XR Interaction Toolkit samples.

The textures, slides and sound effects were generated for this project, and the full list of assets with licences is in the detailed README.

## Licence

My own code and generated content are under the [MIT licence](LICENSE). Third-party assets and packages in the repo keep their original licences, listed above. The Unity template and sample files are under the Unity Companion License, and the Meta XR SDK is under Meta's own terms. The MIT licence doesn't cover any of those.
