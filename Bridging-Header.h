#import <CoreGraphics/CoreGraphics.h>

// Private CoreGraphics/SkyLight API — soft-connects/disconnects a display,
// exactly like BetterDisplay's "Disconnect" feature.
extern CGError CGSConfigureDisplayEnabled(CGDisplayConfigRef config,
                                          CGDirectDisplayID display,
                                          bool enabled);

// Private DisplayServices API — real hardware brightness for the built-in panel
// (same mechanism MonitorControl uses). Returns 0 on success.
extern int DisplayServicesSetBrightness(CGDirectDisplayID display, float brightness);
extern int DisplayServicesGetBrightness(CGDirectDisplayID display, float *brightness);
