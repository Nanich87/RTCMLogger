/* rtkw_encoder.h - flat C API: raw GNSS measurements -> RTCM3 MSM7 (via RTKLIB) */
#ifndef RTKW_ENCODER_H
#define RTKW_ENCODER_H

#ifdef __cplusplus
extern "C" {
#endif

#if defined(_WIN32)
#define RTKW_API __declspec(dllexport)
#else
#define RTKW_API __attribute__((visibility("default")))
#endif

/* constellation ids (stable across the P/Invoke boundary) */
#define RTKW_SYS_GPS 0
#define RTKW_SYS_GLO 1
#define RTKW_SYS_GAL 2
#define RTKW_SYS_QZS 3
#define RTKW_SYS_CMP 4

/* flags */
#define RTKW_F_PR   0x01   /* pr_m valid  */
#define RTKW_F_ADR  0x02   /* adr_m valid */
#define RTKW_F_PRR  0x04   /* prr_mps valid */

/* LLI bits (same meaning as RINEX/RTKLIB) */
#define RTKW_LLI_SLIP 0x01
#define RTKW_LLI_HALF 0x02

/* one signal of one satellite. Blittable: keep layout in sync with C# RtkwMeas */
typedef struct {
    int    sys;        /* RTKW_SYS_*                                           */
    int    prn;        /* PRN / slot number (QZSS: 193..202, GLO: 1..24)       */
    int    fcn;        /* GLONASS frequency channel -7..6 (ignored otherwise)  */
    int    flags;      /* RTKW_F_*                                             */
    char   band;       /* RINEX obs code, 1st char: '1','2','5','7'            */
    char   attr;       /* RINEX obs code, 2nd char: 'C','I','Q','X',...        */
    unsigned char lli; /* RTKW_LLI_*                                           */
    unsigned char pad;
    double pr_m;       /* pseudorange at receive time, m                       */
    double adr_m;      /* accumulated delta range, m (sign as range)           */
    double prr_mps;    /* pseudorange rate, m/s (positive = range increasing)  */
    double cn0;        /* dB-Hz                                                */
} rtkw_meas_t;

/* create/destroy an encoder (keeps lock-time and phase-offset state per sat) */
RTKW_API void *rtkw_enc_create(int staid);
RTKW_API void  rtkw_enc_destroy(void *h);

/* Encode one epoch into concatenated RTCM3 frames (1077/1087/1097/1117/1127).
 *   week, tow_ms : GPST of the epoch, already rounded to integer ms
 *   dt_s         : t_rx(true) - t_rx(rounded), |dt_s| <= 0.5 ms. The facade
 *                  shifts P and ADR by -c*dt_s so the epoch label is exact.
 * returns number of bytes written to out, 0 if nothing to send, <0 on error  */
RTKW_API int rtkw_enc_epoch(void *h, int week, long long tow_ms, double dt_s,
                            const rtkw_meas_t *m, int n,
                            unsigned char *out, int cap);

/* number of signals dropped by the last rtkw_enc_epoch call (unsupported
 * signal for MSM, no wavelength, overflow...) - handy for diagnostics        */
RTKW_API int rtkw_enc_last_dropped(void *h);

#ifdef __cplusplus
}
#endif
#endif
