# Timers

Open the Timers tab in BrimDeck. Under Settings → Plugins → Timers, enable, disable, and reorder Pomodoro, Countdown, and Stopwatch, or change each mode's settings. The settings button on the Timers tab opens the timer's general settings.

Drag a six-dot handle under Components to reorder the timer tabs. Disabling a mode hides its tab and settings group and keeps its order and preferences. The default mode can follow the last used mode or open a fixed one. An active session takes precedence. Use Expanded view settings to control page visibility, page order, and size.

Disabling the active mode ends that session. Disabling the plugin system saves paused progress for manual resume. If all three modes are disabled, the Timers tab still offers a settings link.

## Timer modes

- **Pomodoro:** 25-minute focus, 5-minute short breaks and a 15-minute long break after four focus sessions by default. All are adjustable. Focus automatically starts a break; the next focus session requires a click.
- **Countdown:** 1, 5, 10 and 25-minute presets, or separate hour, minute and second controls (1 second to 99:59:59). A completed timer remains until dismissed with End.
- **Stopwatch:** pause, resume, reset and up to 200 laps, with split and cumulative times. Settings controls lap recording, the lap limit and hundredths in records.

Only one session runs at a time. End it before starting another mode.

## Controls and presentation

Start morphs the configuration panel into an expanded control strip. The circular button pauses or resumes, the phase label and time form one entry into settings and laps. End the session from that page. The strip follows the notch or capsule shape and has no close button. The strip stays open until the pointer first enters it; leaving then uses the normal closing delay. Esc collapses it without stopping the timer.

The compact island shows time, status and progress. Hover to reopen controls; select the phase label to return to Timers and browse the other pages. Temporary input-method notifications restore the timer when finished. Full-screen visibility rules, line mode, themes and reduced motion remain effective.

## Adaptive panel

None of the timer pages scroll. Narrow panels stack cards; wide panels place timing and configuration or records side by side. Size tiers adjust spacing, type and card arrangement. Normal panels show editors directly. Very short Pomodoro panels show every parameter as a summary that opens its own editing view; short countdown panels offer Set duration. Back or Escape returns to the original page.

Lap records use pages sized to the available space. Stopwatches beyond 99 hours retain the complete elapsed time, using fitted text when the rolling wheels have too few positions. Newer/Older controls reach every record. Recording a lap or changing pages updates only the records; the clock and actions stay in place. Reflow shares the usage, music and monitor content handover animation and respects reduced motion.

## Adjusting duration

Each widget’s settings page holds its own Pomodoro rhythm, default countdown duration or stopwatch recording options. Pomodoro and stopwatch session preferences are captured at start; editing defaults does not alter a running session.

Click minus/plus, hold to accelerate, or drag digits vertically with a short inertial coast. Double-click or press Enter/F2 to type; Enter commits and Escape cancels. Arrows adjust by one, Shift+arrow and Page Up/Down by ten, and Home/End select a limit.

Digits roll individually, with base-sixty time carries and borrows. Live time reserves its digits to keep the island stable. Reduced motion updates immediately. Editing and dragging keep the panel open. Unrelated settings keep the same editor; resizing, theme and language changes preserve uncommitted input and validation state. Preference edits synchronize across panels.

## Sleep and persistence

Sleep pauses the session; resume manually after waking. Normal exit saves progress, and reopening restores it paused. `timer-session.json` is stored beside the application settings. Display ticks do not write files. After an abnormal exit, recovery uses the last start, pause, lap or phase checkpoint.

Ending a session clears its laps and keeps duration preferences.
