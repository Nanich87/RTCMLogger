/* rtkw_rtk.h : on-device RTK engine (RTKLIB rtksvr) for the Android wrapper.
 *
 * Rover : TCP client to 127.0.0.1:<rover_port> (RTCM3 MSM served by the app)
 * Base  : NTRIP client "user:pass@host:port/mount" (RTCM3, handled by RTKLIB)
 */
#ifndef RTKW_RTK_H
#define RTKW_RTK_H

#ifdef __cplusplus
extern "C" {
#endif

#if defined(_WIN32)
#define RTKW_API __declspec(dllexport)
#else
#define RTKW_API __attribute__((visibility("default")))
#endif

typedef struct rtkw_rtk rtkw_rtk_t;

/* flat, blittable solution snapshot (all fields naturally aligned, 8-byte multiple) */
typedef struct {
    int    stat;        /* 0 none,1 fix,2 float,3 sbas,4 dgps,5 single,6 ppp */
    int    ns;          /* satellites used */
    int    week;        /* GPS week of solution */
    int    running;     /* 1 when server thread is running */
    double tow;         /* GPS time of week (s) */
    double lat, lon;    /* deg (WGS84) */
    double height;      /* m ellipsoidal */
    double x, y, z;     /* ECEF (m) */
    double sde, sdn, sdu; /* 1-sigma (m) */
    double age;         /* age of differential (s) */
    double ratio;       /* AR ratio */
    double baseline;    /* rover-base distance (m), 0 if unknown */
    int    rov_state;   /* stream state: -1 err,0 closed,1 open(no data),2 waiting,3 active */
    int    base_state;
    unsigned int rov_bytes;
    unsigned int base_bytes;
    int    rov_obs;     /* rover obs epochs decoded */
    int    base_obs;    /* base obs epochs decoded */
    int    nav_msgs;    /* ephemeris messages decoded (base + ephemeris stream) */
    int    pad;
    char   msg[128];    /* stream status text */
} rtkw_solution_t;

RTKW_API rtkw_rtk_t *rtkw_rtk_create(void);
RTKW_API void        rtkw_rtk_destroy(rtkw_rtk_t *h);

/* conf_path : RTKLIB .conf file or NULL/"" for built-in phone defaults.
 * base_path : "user:pass@host:port/mount" (NTRIP) or NULL/"" for no base (then no RTK).
 * rover_port: local TCP port of the rover RTCM server.
 * eph_path : optional second stream (same syntax as base_path) used only for ephemeris messages.
 * dgnss    : 1 = code-only DGNSS (phones that report no carrier phase), 0 = kinematic RTK.
 * Returns 1 on success, 0 on failure (text in err). */
RTKW_API int  rtkw_rtk_start(rtkw_rtk_t *h, const char *conf_path, int rover_port,
                             const char *base_path, const char *eph_path, int dgnss,
                             char *err, int errcap);
RTKW_API void rtkw_rtk_stop(rtkw_rtk_t *h);

/* Position (WGS84 deg/deg/m ellipsoidal) reported to the NTRIP caster as NMEA GGA
 * (VRS / nearest-base mountpoints disconnect clients that never send it).
 * Nothing is sent until the first call; afterwards GGA goes out every 2 s. */
RTKW_API int  rtkw_rtk_set_position(rtkw_rtk_t *h, double lat_deg, double lon_deg, double height_m);
RTKW_API int  rtkw_rtk_get_solution(rtkw_rtk_t *h, rtkw_solution_t *out);

#ifdef __cplusplus
}
#endif

#endif
