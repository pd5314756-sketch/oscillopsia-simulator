# Oscillopsia simulator

A web page that lets someone with healthy balance organs see what oscillopsia from
bilateral vestibular loss looks like. Open it on an iPhone, clip the phone into a
headset, and look around: the rear camera shows the real world, one image per eye, and
the phone's motion sensors make the picture smear when you turn your head, bounce with
each step, and jump back into place afterwards.

Nothing is installed and nothing leaves the phone: the camera picture is only drawn on
the screen.

## Using it on an iPhone

1. Open the page's link in **Safari**, holding the phone **upright**. You get the
   settings as one scrolling list, with a small live picture above them.
2. Press **Turn on camera and motion**, and choose **Allow** for both.
3. Set things up. The picture at the top shows each change as you make it, including
   *Next camera* and *Picture size*.
4. **Turn the phone sideways.** The settings disappear and the two-image headset view
   takes over. Put the phone in the headset.
5. **Turn it upright again** whenever you want the settings back.

In the headset view, **tap** the screen to switch the simulation on and off, to
compare with normal vision.

If turning the phone does nothing, Portrait Orientation Lock is on: swipe down from the
top-right corner of the screen and tap the padlock. The page tells you when it sees
this.

On a computer the settings are a panel over the picture: START closes it, and a
double-click brings it back.

**To hide Safari's address bar**, add the page to the Home Screen: tap Share (it may
be under the ••• button), choose **Add to Home Screen**, then open **Oscillopsia** from
the new icon. Opened that way it fills the whole screen. Safari on the iPhone does not
let a page hide the bar by itself; the page says this until you have done it.

Settings are remembered on that phone.

## Settings

Tap the name of any setting (each has a small **?** beside it) for a short pop-up
explaining what it does. The preset in use is highlighted; none is highlighted when the
"Balance reflex remaining" slider sits between two of them.

**Simulation.** Presets from Healthy to Severe, then sliders for how much balance
reflex remains, how long the blur is, how far the image drifts before it jumps back,
how much it bounces with each step, and which movements count as slow enough to stay
clear. "Demo walking" moves the picture by itself for showing on a phone in the hand.

**Headset fit.** Set once for your headset:

1. *Distance between lens centres*: adjust until the two images merge without strain.
2. *Lens strength (world size)*: lift the headset on and off while looking at a
   doorway. If the world looks too big through the headset, lower the number.
3. *Straighten curved edges*: if door frames bend inward near the edge of view, raise
   it; if they bulge outward, lower it.

**Camera & motion.**

- *Next camera*: the page picks the ultra-wide rear camera when it can tell which one
  that is. If the picture looks zoomed in, press this until it is wide.
- *Picture size*: steps through camera picture sizes. Squarer ones can see further up
  and down; if one makes the view narrower instead, step on.
- *Camera delay correction*: the camera picture is always slightly late, which makes
  the world swim a little even with the simulation off. Choose the Healthy preset,
  shake your head gently, and pick the value where the world moves least.
- *Reverse direction*: if the world follows your head instead of sliding against it,
  reverse that direction.

## How wide the view is

Natural vision is roughly 200 degrees wide. A phone in a headset reaches about 100:
the iPhone's ultra-wide camera sees about 105 degrees across and headset lenses show
100 to 110. It is like looking through ski goggles. The page uses all of it.

## With a Google Cardboard viewer

The headset settings start out set for Google Cardboard (the 2015 design with the
button on top). The "Use its settings" button beside "Google Cardboard viewer", under Headset fit,
puts them back if you change them.

- **Cut a camera hole.** The front flap covers the phone's rear camera. With the
  phone in place, mark where the camera cluster sits and cut a generous opening
  there, about 3 cm square, so the ultra-wide lens does not see cardboard edges.
- **Take the phone out of its case** and centre it on the viewer's middle line.
- **The viewer's button is a tap.** One press switches the simulation on and off.
  For the settings, take the phone out and hold it upright.
- Cardboard has no head strap. Hold it to your face, or add an elastic strap if you
  want both hands free.

## Other headsets

- **An open front or removable front cover**, so the rear camera (in the corner of the
  phone) can see out.
- **Room for your phone** without its case.
- **A head strap** and **adjustable lens spacing**.
- **The widest lenses you can find**; 110 degrees is about the most on offer.

## How the simulation works

A healthy inner ear turns the eyes against every head movement, so the world stays
still on the retina. With bilateral vestibular loss the eyes are carried along with
the head and the world appears to move the opposite way. The page reproduces that for
a healthy viewer by rotating the camera picture the same way.

- **Slip.** Image movement = head rotation x (1 - reflex remaining). Bilateral
  vestibulopathy is diagnosed at a reflex gain below 0.6; the Severe preset uses 0.1.
- **Slow movements stay clear.** Vision can hold a target by itself below roughly 1 Hz
  and 30 degrees per second.
- **Blur.** Sharp vision needs the image to move less than about 4 degrees per second
  on the retina. The picture is smeared along the direction of slip.
- **Jumps.** Once gaze has drifted about 2.5 degrees for about 0.13 seconds, a
  catch-up eye movement snaps it back.
- **Steps.** Head pitch while walking comes from the gyroscope; the up-down bobbing
  comes from the accelerometer and is shown as it would look for something 2 metres
  away.

## Limits

- Both eyes get the same camera picture, so there is no depth from the camera.
- The camera delay and the screen's 60 pictures per second add a little swim and
  flicker of their own.
- Small print will not be readable even when still: detail is limited by the camera's
  video picture and by the screen seen through magnifying lenses.

## Safety

This deliberately makes vision unstable, and the headset shows only about half the
natural width of vision. Start seated; stand and walk only in a clear space with
someone beside you; stop if you feel sick. Anyone who already has a balance disorder is
at real risk of falling with it on.

## Files

- `index.html`: the page and settings panel
- `app.js`: camera, motion sensors and drawing
- `model.js`: the eye-movement model
- `help.js`: the pop-up explanations for each setting
- `unity/`: an earlier Unity version of the same app, for building a native iPhone app
  on a Mac

The page must be served over https (GitHub Pages does this); browsers do not allow
camera or motion access otherwise.
