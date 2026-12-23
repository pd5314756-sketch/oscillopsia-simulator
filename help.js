// Short explanations shown when the name of a setting is tapped. Paragraphs are
// separated by a blank line.

export const HELP = {
  preset: `Quick starting points for how much of the balance reflex is left.

Healthy: the reflex works fully, so the picture stays steady. Use it to compare.
Mild: about 60% left.
Moderate: about 35% left.
Severe: about 10% left, close to complete loss on both sides.

Choosing one moves the "Balance reflex remaining" slider. The highlighted button is the one in use; none is highlighted when the slider sits somewhere in between.`,

  'sim.vorGain': `The inner ear normally turns the eyes the opposite way to every head movement, which keeps the world still. This is how much of that reflex is left.

100% is healthy. The lower it goes, the more the picture slides and smears whenever the head moves.`,

  'sim.blurPersistenceSec': `How much the picture smears while it is sliding. Higher gives longer streaks during a head turn.

At 0 there is no smear: the picture still slides and jumps, but stays sharp.`,

  'sim.saccadeThresholdDeg': `When the picture has slid this far off target, the eyes make a quick catch-up jump to get back onto it.

A small number gives frequent small jumps. A large number lets the picture drift further and then jump harder. It has no effect while "Catch-up jumps" is off.`,

  'sim.stepBounce': `How strongly the picture bobs up and down with each footstep.

1× matches the real up-and-down movement of the head for something about 2 metres away. 0 turns the bounce off.`,

  'sim.pursuitCutoffHz': `Even without the balance reflex, the eyes can follow slow movement by sight alone. Head movements slower than this stay fairly steady; faster ones slip.

The number is in back-and-forth movements per second (Hz). Lower it to make slow head movements slip as well.`,

  effectOn: `Switches the whole effect on or off. Off shows the plain camera picture, for comparing with normal vision.

In the headset view, a tap on the screen (or the button on a Cardboard viewer) does the same thing.`,

  'sim.saccades': `The quick eye movements that snap the picture back after it has drifted.

Off: the picture only drifts and is pulled back smoothly, with no sudden jumps.`,

  demoMotion: `Moves the picture by itself, as if someone were walking and turning their head, and ignores the phone's own movement.

Useful for showing the effect on a phone held still. Turn it off before using the headset.`,

  splitScreen: `On: the screen shows two pictures side by side, one for each eye, shaped for the headset's lenses.

Off: one plain picture filling the screen, for watching without a headset.`,

  cardboard: `Sets the lens settings below to match a Google Cardboard viewer (the 2015 design with the button on top): lenses 64 mm apart, lens strength 39 mm, straightening 1.00, picture centred.

Use it to get back to a known starting point after experimenting.`,

  lensSeparationMm: `How far apart the centres of the two pictures are on the screen. It should match the distance between the centres of the headset's two lenses.

If you see double, or your eyes feel strained, change it a little at a time.`,

  lensFocalMm: `Matches the picture to the strength of the headset's lenses, which sets how large the world looks.

If things look bigger or closer than in real life, lower the number. If they look smaller or further away, raise it.`,

  distortion: `Headset lenses bend straight lines near the edges of the view. This bends the picture the opposite way beforehand to cancel that.

If door frames bow inward at the edges, raise it. If they bulge outward, lower it. 0 is no correction.`,

  verticalOffsetMm: `Moves both pictures up or down on the screen so that their centres line up with the lenses.

Use it if the phone sits high or low in the headset.`,

  camera: `The phone has more than one camera. The page tries to pick the rear ultra-wide one (the 0.5× camera), which gives the widest view.

If the picture looks zoomed in, or shows your face, press the button until you get the wide rear view. The choice is remembered.`,

  pictureSize: `Steps through the picture shapes the camera can give. Squarer ones see further up and down.

If one makes the view narrower or jerky, press the button again to move on.`,

  cameraFovDeg: `How wide an angle the camera sees from one side of its picture to the other. The page needs this to show things at life size.

Auto uses 104° for the ultra-wide camera and 66° for the ordinary one. Change it only if things still look the wrong size after setting the lens strength.`,

  zoom: `1× shows the world at life size.

Below 1 fits more into view but makes everything look smaller and further away. Above 1 magnifies. Leave it at 1 for a true-to-life view.`,

  latencyMs: `The camera picture always reaches the screen a moment late, which by itself makes the world swim when you move. This shifts the picture to cancel that delay.

To set it: choose the Healthy preset, shake your head gently, and pick the value where the world swims least.`,

  reverse: `Only needed if the picture moves the wrong way. When you move your head, the world should seem to slide the opposite way, as if lagging behind, not run ahead with you.

If one direction is wrong, press its button: Left / right for turning, Up / down for nodding, Tilt for leaning ear to shoulder. A highlighted button means that direction is reversed.`,

  showReadout: `Shows technical readings in the headset view: camera picture size and speed, whether the motion sensors are live, how fast the head is turning and how far the picture is off target.

Useful for finding faults. Leave it off otherwise.`,
};
