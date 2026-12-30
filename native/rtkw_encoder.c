/* rtkw_encoder.c - raw measurements -> RTCM3 MSM7 using RTKLIB's encoder */
#include <stdlib.h>
#include <string.h>
#include <math.h>
#include "rtkw_compat.h"
#include "rtkw_encoder.h"
#ifdef RTKW_DEBUG
#include <stdio.h>
#define DROP(why) fprintf(stderr,"drop sys=%d prn=%d %c%c: %s\n",s->sys,s->prn,s->band,s->attr,why)
#else
#define DROP(why) ((void)0)
#endif

typedef struct {
    rtcm_t rtcm;
    int    dropped;
} enc_t;

static int to_rtklib_sys(int s)
{
    switch (s) {
        case RTKW_SYS_GPS: return SYS_GPS;
        case RTKW_SYS_GLO: return SYS_GLO;
        case RTKW_SYS_GAL: return SYS_GAL;
        case RTKW_SYS_QZS: return SYS_QZS;
        case RTKW_SYS_CMP: return SYS_CMP;
    }
    return 0;
}
static int msm_supported(int sys, const char *sig)
{
    const char **tab;
    int i;
    switch (sys) {
        case SYS_GPS: tab=msm_sig_gps; break;
        case SYS_GLO: tab=msm_sig_glo; break;
        case SYS_GAL: tab=msm_sig_gal; break;
        case SYS_QZS: tab=msm_sig_qzs; break;
        case SYS_CMP: tab=RTKW_MSM_CMP; break;
        default: return 0;
    }
    for (i=0;i<32;i++) if (*tab[i]&&!strcmp(tab[i],sig)) return 1;
    return 0;
}
RTKW_API void *rtkw_enc_create(int staid)
{
    enc_t *e=(enc_t *)calloc(1,sizeof(enc_t));
    if (!e) return NULL;
    if (!init_rtcm(&e->rtcm)) { free(e); return NULL; }
    e->rtcm.staid=staid&0xFFF;
    return e;
}
RTKW_API void rtkw_enc_destroy(void *h)
{
    enc_t *e=(enc_t *)h;
    if (!e) return;
    free_rtcm(&e->rtcm);
    free(e);
}
RTKW_API int rtkw_enc_last_dropped(void *h)
{
    return h?((enc_t *)h)->dropped:0;
}

/* drop weakest satellites of one system until nsat*nsig <= 64 (MSM cell mask) */
static void limit_cells(rtcm_t *r, int sys)
{
    for (;;) {
        unsigned char sigs[256]={0};
        int nsat=0,nsig=0,i,j,worst=-1;
        double wsnr=1e9;
        for (i=0;i<r->obs.n;i++) {
            obsd_t *d=r->obs.data+i;
            if (satsys(d->sat,NULL)!=sys) continue;
            nsat++;
            for (j=0;j<NFREQ;j++) if (d->code[j]) sigs[d->code[j]]=1;
        }
        for (i=0;i<256;i++) nsig+=sigs[i];
        if (nsat*nsig<=64) return;
        for (i=0;i<r->obs.n;i++) {
            obsd_t *d=r->obs.data+i;
            double best=0;
            if (satsys(d->sat,NULL)!=sys) continue;
            for (j=0;j<NFREQ;j++) if (d->SNR[j]>best) best=d->SNR[j];
            if (best<wsnr) { wsnr=best; worst=i; }
        }
        if (worst<0) return;
        r->obs.data[worst].sat=0;   /* encoder skips sat==0 */
    }
}

RTKW_API int rtkw_enc_epoch(void *h, int week, long long tow_ms, double dt_s,
                            const rtkw_meas_t *m, int n,
                            unsigned char *out, int cap)
{
    static const int order[5]={SYS_GPS,SYS_GLO,SYS_GAL,SYS_QZS,SYS_CMP};
    static const int mtype[5]={1077,1087,1097,1117,1127};
    enc_t *e=(enc_t *)h;
    rtcm_t *r;
    int idx[MAXSAT+1],i,k,total=0,last=-1,has[5]={0};
    gtime_t t;
    obsd_t data0={{0}};

    if (!e||!out||n<0) return -1;
    r=&e->rtcm;
    e->dropped=0;

    t=gpst2time(week,0.0);
    t.time+=(time_t)(tow_ms/1000);
    t.sec=(double)(tow_ms%1000)*1E-3;
    r->time=t;
    r->obs.n=0;
    for (i=0;i<=MAXSAT;i++) idx[i]=-1;

    for (i=0;i<n;i++) {
        const rtkw_meas_t *s=m+i;
        char obs[3]={s->band,s->attr,0};
        unsigned char code;
        int sys=to_rtklib_sys(s->sys),sat,slot;
        double lam;
        obsd_t *d;

        if (!sys||!(sat=satno(sys,s->prn))||!(s->flags&RTKW_F_PR)) { DROP("satno/flags"); e->dropped++; continue; }
        if (!(code=rtkw_code_sys(sys,obs))||!msm_supported(sys,rtkw_codestr(code))) { DROP("code/msm table"); e->dropped++; continue; }
        if ((slot=rtkw_slot(sys,code))<0) { DROP("slot"); e->dropped++; continue; }

        if (sys==SYS_GLO) {
            int prn=s->prn;
            if (s->fcn<-7||s->fcn>6) { e->dropped++; continue; }
            r->nav.geph[prn-1].sat=sat;
            r->nav.geph[prn-1].frq=s->fcn;
        }
        lam=rtkw_lambda(sat,code,&r->nav);

        if (idx[sat]<0) {
            if (r->obs.n>=MAXOBS) { e->dropped++; continue; }
            idx[sat]=r->obs.n++;
            r->obs.data[idx[sat]]=data0;
            r->obs.data[idx[sat]].time=t;
            r->obs.data[idx[sat]].sat=(unsigned char)sat;
            r->obs.data[idx[sat]].rcv=1;
        }
        d=r->obs.data+idx[sat];
        if (d->code[slot]) { DROP("slot taken"); e->dropped++; continue; }   /* slot already taken */

        d->code[slot]=code;
        d->P[slot]=s->pr_m-CLIGHT*dt_s;
        if (lam>0.0) {
            if (s->flags&RTKW_F_ADR) d->L[slot]=(s->adr_m-CLIGHT*dt_s)/lam;
            if (s->flags&RTKW_F_PRR) d->D[slot]=(float)(-s->prr_mps/lam);
        }
        rtkw_set_snr(d,slot,s->cn0);
        d->LLI[slot]=s->lli&3;
        has[(sys==SYS_GPS)?0:(sys==SYS_GLO)?1:(sys==SYS_GAL)?2:(sys==SYS_QZS)?3:4]=1;
    }
    for (k=0;k<5;k++) if (has[k]) { limit_cells(r,order[k]); last=k; }
    if (last<0) return 0;

    for (k=0;k<5;k++) {
        if (!has[k]) continue;
        if (!RTKW_GEN_RTCM3(r,mtype[k],k!=last)) continue;
        if (total+r->nbyte>cap) return -2;
        memcpy(out+total,r->buff,r->nbyte);
        total+=r->nbyte;
    }
    return total;
}
