# Changelog

## 1.1.0
- Updated for Big Walk VR 1.2.7 (1.0.0 broke VR rendering on right-stick click after that update).
- Removed GRIP MODE: Big Walk VR now has its own GRAB MODE (HOLD / TOGGLE).
- VIRTUAL CROUCH is now STICK CROUCH (HOLD / TOGGLE): hold is the VR mod's own right-stick-down crouch; toggle is this plugin's. The plugin's own camera drop is gone because the VR mod lowers the view itself.
- Any change inside the VR mod now disables the affected feature and logs an error instead of stopping VR.

## 1.0.0
First public release.
- AUTO SPRINT row in Settings > Big Walk VR: sprint whenever the left joystick is pushed.
- GRIP MODE row (HOLD / TOGGLE): with TOGGLE, one grip squeeze grabs and keeps the item; squeeze again and it drops when you let go.
- VIRTUAL CROUCH row (OFF / HOLD / TOGGLE): pull the right joystick back to crouch; jumping cancels a toggled crouch; the VR view is lowered while crouched.
- Right joystick click toggles sit / stand (optional hold-to-recalibrate-height in the config).
