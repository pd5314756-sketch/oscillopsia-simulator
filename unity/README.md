# Oscillopsia simulator

An iPhone app that lets someone with healthy balance organs see what oscillopsia from
bilateral vestibular loss looks like. The phone sits in a clip-in headset. The rear
camera shows the real world, one image per eye, and the phone's gyroscope and
accelerometer drive the instability: the picture smears when the wearer turns their
head, bounces with each step, and jumps back into place afterwards.

Unity is only the build tool. There is no game or virtual scene.

## What you need

- An iPhone with an ultra-wide rear camera (the 11 and later, except single-camera
  models such as the SE and 16e). Other iPhones work, but show the world through a
  small window.
- A Mac with Xcode, to put the app on the phone.
- Unity 2021.3 or later with the iOS Build Support module.
- A phone headset that leaves the rear camera uncovered (see "Choosing a headset").

## Install

1. In Unity Hub, create a new 3D project (Built-in or Universal pipeline both work).
2. Copy the `Assets/OscillopsiaSim` folder from this package into the project's
   `Assets` folder.
3. Unity offers to set things up; accept, or choose **Oscillopsia > Set Up Scene and
   iPhone Settings** from the menu bar. If it says the input setting changed, restart
   Unity.
4. Press Play to preview. Without a phone it uses your webcam (or a test grid) and
   canned walking movement.
5. **File > Build Settings** (called Build Profiles in Unity 6) **> iOS > Switch
   Platform > Build**. Open the generated project in Xcode, pick your team under
   Signing & Capabilities, connect the iPhone and press Run. Allow camera access when
   the app asks.

## How wide the view is

Natural vision is roughly 200 degrees wide. A phone in a headset cannot reach that:
the iPhone's ultra-wide camera sees about 105 degrees across, and headset lenses show
about 100 to 110 degrees. The result is like looking through ski goggles, with black
beyond the edges. The app uses all of it: the picture runs to the edges of the screen,
it uses the ultra-wide camera, and it picks a squarer (4:3) camera picture when the
phone offers a sharp one, because that sees further up and down than widescreen.

Two things widen it further if you want:

- **Next picture size** (Camera & motion tab) steps through what the camera offers.
  Squarer sizes are taller; some phones only offer them at low sharpness.
- **Zoom below 1** squeezes more of the world in, at the cost of things looking
  smaller and further away than they are.

## Using it

The app opens on a settings panel. Press **START**, then put the phone in the headset.

- **Tap** the screen: simulation on / off, to compare with normal vision.
- **Double-tap**: back to settings.

Settings are remembered between launches.

### Simulation tab

| Setting | What it does |
| --- | --- |
| Preset | Healthy, Mild, Moderate, Severe |
| Balance reflex remaining | How much of the normal eye-stabilising reflex is left. 100 % is healthy, 0 % is none. |
| Blur when moving | How long the smear is for a given head speed |
| Jump back after drifting | How far the image drifts before it snaps back |
| Bounce with each step | Vertical bobbing while walking |
| Steady for movements slower than | Slow movements stay clear; this sets where "slow" ends |
| Demo: pretend to walk | Moves the picture by itself, for showing on a phone in the hand |

You are the reference: wear it yourself and adjust until it looks like what you see.

### Headset fit tab

Every headset is different, so set these once for yours.

1. **Distance between lens centres**: adjust until the two images merge into one
   without eye strain.
2. **Lens strength (world size)**: lift the headset on and off while looking at a
   doorway. If the world looks too big through the headset, lower the number.
3. **Straighten curved edges**: if door frames bend inward near the edge of view,
   raise it; if they bulge outward, lower it.

### Camera & motion tab

- **Next camera** steps through the phone's cameras. The app picks the ultra-wide one
  by default.
- **Picture size** is chosen automatically; press it to step through the sizes the
  camera offers.
- **Camera delay correction**: the camera picture is always slightly late, which makes
  the world swim a little even with the simulation off. Choose the Healthy preset,
  shake your head gently, and pick the value where the world moves least.
- **Reverse direction**: if the world follows your head instead of sliding against it,
  reverse that direction.

## Choosing a headset

Look for:

- **An open front or removable front cover.** The rear camera sits in the corner of
  the phone and must see out. Many closed "VR goggles" block it.
- **Enough room for your phone.** Check the maker's maximum phone size against your
  iPhone without its case. The regular iPhone 17 is about 150 x 72 x 8 mm.
- **The widest lenses you can find.** Listings quote a field of view; 110 degrees is
  about the most on offer.
- **A head strap**, so both hands are free.
- **Adjustable lens spacing**, and focus adjustment if you can get it.

## How the simulation works

A healthy inner ear turns the eyes against every head movement, so the world stays
still on the retina. With bilateral vestibular loss the eyes are carried along with
the head and the world appears to move the opposite way. The app reproduces that for a
healthy viewer by rotating the camera picture the same way.

- **Slip.** Image movement = head rotation x (1 - reflex remaining). Clinically,
  bilateral vestibulopathy is diagnosed at a reflex gain below 0.6; the Severe preset
  uses 0.1.
- **Slow movements stay clear.** Vision can hold a target by itself below roughly 1 Hz
  and 30 degrees per second, so the model removes slow drift.
- **Blur.** Sharp vision needs the image to move less than about 4 degrees per second
  on the retina. The picture is smeared along the direction of slip.
- **Jumps.** Once gaze has drifted about 2.5 degrees for about 0.13 seconds, a
  catch-up eye movement snaps it back. This is the jerk after a head turn.
- **Steps.** Head pitch while walking comes straight from the gyroscope. The up-down
  bobbing of the head comes from the accelerometer and is shown as it would look for
  something 2 metres away.

The model is in `Runtime/OscillopsiaModel.cs`; every number above is a setting there.

## Limits

- Both eyes get the same camera picture, so there is no depth from the camera.
- The camera delay and the 60 pictures per second of the screen add some swim and
  flicker of their own.
- Detail is limited by the ultra-wide camera's video resolution and by the screen
  seen through magnifying lenses. Small print will not be readable even when still.

## Safety

This deliberately makes vision unstable, and the headset shows only about half the
natural width of vision. Wearers
should start seated, then stand and walk only in a clear space with someone beside
them, and stop if they feel sick. Anyone who already has a balance disorder, including
you while tuning it, is at real risk of falling with it on.

## Files

- `Runtime/OscillopsiaApp.cs`: camera, sensors, drawing and the settings panel
- `Runtime/OscillopsiaModel.cs`: the eye-movement model and sensor axis handling
- `Runtime/ViewGeometry.cs`: lining the two images up with the headset lenses
- `Resources/OscillopsiaStereo.shader`, `OscillopsiaCore.cginc`: the per-pixel drawing
- `Editor/OscillopsiaSetup.cs`: the Oscillopsia setup menu
