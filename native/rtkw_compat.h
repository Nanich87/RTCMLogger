/* rtkw_compat.h - hides API differences between RTKLIB 2.4.3-b34 (tomojitakasu) and RTKLIB-EX / demo5-style forks.
 * RTKW_RTKLIB_EX is defined by CMake when rtklib.h declares code2freq().                                          */
#ifndef RTKW_COMPAT_H
#define RTKW_COMPAT_H
#include <math.h>
#include "rtklib.h"

#ifdef RTKW_RTKLIB_EX
extern const char *msm_sig_gps[32], *msm_sig_glo[32], *msm_sig_gal[32], *msm_sig_qzs[32], *msm_sig_bds[32];
#define RTKW_MSM_CMP msm_sig_bds
#define RTKW_GEN_RTCM3(r,t,s) gen_rtcm3((r),(t),0,(s))
static inline unsigned char rtkw_code(const char *o)      { return obs2code(o); }
/* EX follows RINEX 3.04: BeiDou B1I/B1Q/B1X is "2x", not "1x" */
static inline unsigned char rtkw_code_sys(int sys, const char *o)
{ char t[3]={o[0],o[1],0};
  if (sys==SYS_CMP&&t[0]=='1'&&(t[1]=='I'||t[1]=='Q'||t[1]=='X')) t[0]='2';
  return obs2code(t); }
static inline const char   *rtkw_codestr(unsigned char c) { return code2obs(c); }
static inline int rtkw_slot(int sys, unsigned char code)  { int i=code2idx(sys,code); return (i>=0&&i<NFREQ)?i:-1; }
static inline double rtkw_lambda(int sat, unsigned char code, const nav_t *nav)
{ double f=sat2freq(sat,code,nav); return f>0.0?CLIGHT/f:0.0; }
static inline void   rtkw_set_snr(obsd_t *d, int slot, double dbhz) { d->SNR[slot]=(float)(dbhz<0?0:dbhz); }
static inline double rtkw_get_snr(const obsd_t *d, int slot)        { return d->SNR[slot]; }
#else
extern const char *msm_sig_gps[32], *msm_sig_glo[32], *msm_sig_gal[32], *msm_sig_qzs[32], *msm_sig_cmp[32];
#define RTKW_MSM_CMP msm_sig_cmp
#define RTKW_GEN_RTCM3(r,t,s) gen_rtcm3((r),(t),(s))
static inline unsigned char rtkw_code(const char *o)      { int f; return obs2code(o,&f); }
static inline unsigned char rtkw_code_sys(int sys, const char *o) { (void)sys; return rtkw_code(o); }
static inline const char   *rtkw_codestr(unsigned char c) { int f; return code2obs(c,&f); }
static inline int rtkw_slot(int sys, unsigned char code)
{   int f; (void)sys; code2obs(code,&f);
    switch (f) { case 1: return 0; case 2: case 5: return 1; case 3: return 2; }
    return -1; }
static inline double rtkw_lambda(int sat, unsigned char code, const nav_t *nav)
{   int f,f2,sys=satsys(sat,NULL); code2obs(code,&f); f2=f;
    if (sys==SYS_CMP) { if (f==5) f2=2; else if (f==4) f2=3; }
    return satwavelen(sat,f2-1,nav); }
static inline void   rtkw_set_snr(obsd_t *d, int slot, double dbhz)
{ d->SNR[slot]=(unsigned char)fmin(255.0,fmax(0.0,floor(dbhz*4.0+0.5))); }  /* 0.25 dBHz units */
static inline double rtkw_get_snr(const obsd_t *d, int slot)        { return d->SNR[slot]*0.25; }
#endif
#endif
