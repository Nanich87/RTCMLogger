/* rtkw_rtk.c : RTKLIB rtksvr wrapper */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>
#include "rtklib.h"
#include "rtkw_rtk.h"

struct rtkw_rtk {
    rtksvr_t svr;
    int      inited;
    int      running;
    char     rov_path[MAXSTRPATH];
    char     base_path[MAXSTRPATH];
    char     eph_path[MAXSTRPATH];
};

/* callbacks that RTKLIB expects the application to provide */
extern int showmsg(const char *format, ...)
{
    (void)format;

    return 0;
}

extern void settspan(gtime_t ts, gtime_t te)
{
    (void)ts;
    (void)te;
}

extern void settime(gtime_t time)
{
    (void)time;
}

static void set_err(char *err, int cap, const char *text)
{
    if (!err || cap <= 0) {
        return;
    }

    snprintf(err, (size_t)cap, "%s", text);
}

/* "tcp:host:port" | "file:path" | NTRIP "user:pass@host:port/mount" | "" (none) */
static void set_input(int *type, const char **path, const char *spec)
{
    if (strncmp(spec, "tcp:", 4) == 0) {
        *type = STR_TCPCLI;
        *path = spec + 4;
    } else if (strncmp(spec, "file:", 5) == 0) {
        *type = STR_FILE;
        *path = spec + 5;
    } else if (spec[0]) {
        *type = STR_NTRIPCLI;
        *path = spec;
    } else {
        *type = STR_NONE;
    }
}

static void phone_defaults(prcopt_t *p, solopt_t *s, int dgnss)
{
    *p = prcopt_default;
    *s = solopt_default;

    p->mode = PMODE_KINEMA;
    p->nf = 2;                                  /* L1 + L2/L5 */
    p->navsys = SYS_GPS | SYS_GAL | SYS_QZS | SYS_CMP;
    p->elmin = 15.0 * D2R;
    p->modear = ARMODE_CONT;
    p->glomodear = GLO_ARMODE_OFF;
    p->bdsmodear = 1;
    p->dynamics = 0;
    p->tidecorr = 0;
    p->ionoopt = IONOOPT_BRDC;
    p->tropopt = TROPOPT_SAAS;
    p->sateph = EPHOPT_BRDC;
    p->refpos = POSOPT_RTCM;                    /* base position from RTCM 1005/1006 */
    p->rovpos = POSOPT_SINGLE;
    p->minfixsats = 4;
    p->minholdsats = 5;
    p->minfix = 10;
    p->thresar[0] = 3.0;
    p->maxout = 5;

    if (dgnss) {
        p->mode = PMODE_DGPS;                   /* code only: no carrier phase needed */
        p->nf = 1;
        p->modear = ARMODE_OFF;
    }

    s->posf = SOLF_LLH;
    s->times = TIMES_GPST;
    s->outhead = 0;
    s->outopt = 0;
}

RTKW_API rtkw_rtk_t *rtkw_rtk_create(void)
{
    rtkw_rtk_t *h = (rtkw_rtk_t *)calloc(1, sizeof(*h));

    if (!h) {
        return NULL;
    }

    if (!rtksvrinit(&h->svr)) {
        free(h);
        return NULL;
    }

    h->inited = 1;

    return h;
}

RTKW_API void rtkw_rtk_destroy(rtkw_rtk_t *h)
{
    if (!h) {
        return;
    }

    if (h->running) {
        rtkw_rtk_stop(h);
    }

    if (h->inited) {
        rtksvrfree(&h->svr);
    }

    free(h);
}

RTKW_API int rtkw_rtk_start(rtkw_rtk_t *h, const char *conf_path, int rover_port,
                            const char *base_path, const char *eph_path, int dgnss,
                            char *err, int errcap)
{
    prcopt_t popt;
    solopt_t sopt[2];
    filopt_t fopt;
    int strs[8] = {0};
    int fmts[3] = {STRFMT_RTCM3, STRFMT_RTCM3, STRFMT_RTCM3};
    const char *paths[8];
    const char *cmds[3] = {NULL, NULL, NULL};
    const char *cmdp[3] = {NULL, NULL, NULL};
    const char *rcvopts[3] = {"", "", ""};
    double nmeapos[3] = {0, 0, 0};
    char msg[256] = "";
    int i;

    if (!h || !h->inited) {
        set_err(err, errcap, "engine not created");

        return 0;
    }

    if (h->running) {
        set_err(err, errcap, "already running");

        return 0;
    }

    memset(&fopt, 0, sizeof(fopt));
    phone_defaults(&popt, &sopt[0], dgnss);

    if (conf_path && conf_path[0]) {
        opt_t *opts = sysopts;

        resetsysopts();

        if (!loadopts(conf_path, opts)) {
            set_err(err, errcap, "cannot read conf file");

            return 0;
        }

        getsysopts(&popt, &sopt[0], &fopt);
        if (popt.mode < PMODE_DGPS) {
            popt.mode = dgnss ? PMODE_DGPS : PMODE_KINEMA;
        }
    }

    sopt[1] = sopt[0];

    snprintf(h->rov_path, sizeof(h->rov_path), "127.0.0.1:%d", rover_port);
    snprintf(h->base_path, sizeof(h->base_path), "%s", base_path ? base_path : "");
    snprintf(h->eph_path, sizeof(h->eph_path), "%s", eph_path ? eph_path : "");

    for (i = 0; i < 8; i++) {
        paths[i] = "";
    }

    strs[0] = STR_TCPCLI;
    paths[0] = h->rov_path;

    set_input(&strs[1], &paths[1], h->base_path);
    set_input(&strs[2], &paths[2], h->eph_path);

    if (!rtksvrstart(&h->svr, 10, 32768, strs, paths, fmts, 0, cmds, cmdp, rcvopts,
                     0, 0, nmeapos, &popt, sopt, NULL, msg)) {
        set_err(err, errcap, msg[0] ? msg : "rtksvrstart failed");

        return 0;
    }

    /* rtksvrstart forces nmeacycle >= 1000: keep GGA off until we know a position */
    rtksvrlock(&h->svr);
    h->svr.nmeacycle = 0;
    rtksvrunlock(&h->svr);

    h->running = 1;

    return 1;
}

RTKW_API int rtkw_rtk_set_position(rtkw_rtk_t *h, double lat_deg, double lon_deg, double height_m)
{
    double pos[3];
    double rr[3];

    if (!h || !h->running) {
        return 0;
    }

    if (fabs(lat_deg) > 90.0 || fabs(lon_deg) > 180.0) {
        return 0;
    }

    pos[0] = lat_deg * D2R;
    pos[1] = lon_deg * D2R;
    pos[2] = height_m;
    pos2ecef(pos, rr);

    rtksvrlock(&h->svr);
    h->svr.nmeapos[0] = rr[0];
    h->svr.nmeapos[1] = rr[1];
    h->svr.nmeapos[2] = rr[2];
    h->svr.nmeareq = 1;
    h->svr.nmeacycle = 2000;
    rtksvrunlock(&h->svr);

    return 1;
}

RTKW_API void rtkw_rtk_stop(rtkw_rtk_t *h)
{
    const char *cmds[3] = {NULL, NULL, NULL};

    if (!h || !h->running) {
        return;
    }

    rtksvrstop(&h->svr, cmds);
    h->running = 0;
}

RTKW_API int rtkw_rtk_get_solution(rtkw_rtk_t *h, rtkw_solution_t *o)
{
    const sol_t *s;
    double pos[3];
    double rb[3];
    int sstat[8] = {0};
    char msg[1024] = "";
    msg[0] = 0;
    int week = 0;
    int i;

    if (!h || !o) {
        return 0;
    }

    memset(o, 0, sizeof(*o));
    o->running = h->running;

    if (!h->running) {
        return 1;
    }

    rtksvrsstat(&h->svr, sstat, msg);
    o->rov_state = sstat[0];
    o->base_state = sstat[1];
    memcpy(o->msg, msg, sizeof(o->msg) - 1);

    rtksvrlock(&h->svr);

    s = &h->svr.rtk.sol;
    o->stat = s->stat;
    o->ns = s->ns;
    o->age = s->age;
    o->ratio = s->ratio;
    o->rov_bytes = h->svr.stream[0].inb;
    o->base_bytes = h->svr.stream[1].inb;
    /* nmsg[i][0] = obs epochs, [1] = GPS/GAL/BDS/QZS ephemeris, [6] = GLONASS ephemeris */
    o->rov_obs = (int)h->svr.nmsg[0][0];
    o->base_obs = (int)h->svr.nmsg[1][0];
    o->nav_msgs = 0;

    for (i = 0; i < 3; i++) {
        o->nav_msgs += (int)(h->svr.nmsg[i][1] + h->svr.nmsg[i][6]);
    }

    if (s->stat != SOLQ_NONE) {
        o->tow = time2gpst(s->time, &week);
        o->week = week;
        o->x = s->rr[0];
        o->y = s->rr[1];
        o->z = s->rr[2];
        ecef2pos(s->rr, pos);
        o->lat = pos[0] * R2D;
        o->lon = pos[1] * R2D;
        o->height = pos[2];
        {
            double P[9];
            double Q[9];

            P[0] = s->qr[0];
            P[4] = s->qr[1];
            P[8] = s->qr[2];
            P[1] = P[3] = s->qr[3];
            P[5] = P[7] = s->qr[4];
            P[2] = P[6] = s->qr[5];

            if (s->type == 0) {
                covenu(pos, P, Q);
            } else {
                memcpy(Q, P, sizeof(Q));
            }

            o->sde = sqrt(Q[0] > 0.0 ? Q[0] : 0.0);
            o->sdn = sqrt(Q[4] > 0.0 ? Q[4] : 0.0);
            o->sdu = sqrt(Q[8] > 0.0 ? Q[8] : 0.0);
        }

        for (i = 0; i < 3; i++) {
            rb[i] = h->svr.rtk.rb[i];
        }

        if (rb[0] != 0.0 || rb[1] != 0.0 || rb[2] != 0.0) {
            o->baseline = sqrt((s->rr[0] - rb[0]) * (s->rr[0] - rb[0]) +
                               (s->rr[1] - rb[1]) * (s->rr[1] - rb[1]) +
                               (s->rr[2] - rb[2]) * (s->rr[2] - rb[2]));
        }
    }

    rtksvrunlock(&h->svr);

    return 1;
}
