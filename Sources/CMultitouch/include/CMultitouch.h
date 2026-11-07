#ifndef CMULTITOUCH_H
#define CMULTITOUCH_H

#include <stdint.h>

// Layout of one contact as reported by Apple's private MultitouchSupport
// framework. Reverse-engineered by the community (96 bytes per touch).
// Coordinates in `normalized` run 0...1, origin at the bottom-left.

typedef struct {
    float x;
    float y;
} MTPoint;

typedef struct {
    MTPoint position;
    MTPoint velocity;
} MTVector;

typedef struct {
    int32_t  frame;
    double   timestamp;
    int32_t  identifier;
    int32_t  state;        // 1..7, 3 = make, 4 = touching, 5 = break
    int32_t  fingerID;
    int32_t  handID;
    MTVector normalized;
    float    size;
    int32_t  zero1;
    float    angle;
    float    majorAxis;
    float    minorAxis;
    MTVector absolute;
    int32_t  zero2[2];
    float    density;
} MTTouch;

typedef void *MTDeviceRef;

typedef int (*MTContactCallback)(MTDeviceRef device,
                                 MTTouch *touches,
                                 int32_t count,
                                 double timestamp,
                                 int32_t frame);

#endif
