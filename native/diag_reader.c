/*
 * diag_reader.c - copies the GNSS measurement logs of a Qualcomm modem from /dev/diag to stdout.
 * Runs as root, started by the app through su. It only selects which logs are sent; it never
 * writes modem settings. It ends when stdin closes, so it cannot outlive the app.
 *
 * Build (NDK r27 or newer), result in RTCMLogger/Assets/diag_reader_arm64:
 *   aarch64-linux-android24-clang -O2 -s -Wall -Wextra -fPIE -pie -Wl,-z,max-page-size=16384 \
 *       native/diag_reader.c -o RTCMLogger/Assets/diag_reader_arm64
 */
#include <errno.h>
#include <fcntl.h>
#include <poll.h>
#include <signal.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <sys/ioctl.h>
#include <unistd.h>

#define DIAG_IOCTL_SWITCH_LOGGING 7
#define MEMORY_DEVICE_MODE 2
#define DIAG_CON_APSS 1
#define DIAG_CON_MPSS 2
#define USER_SPACE_DATA_TYPE 0x20
#define LOG_CONFIG 0x73
#define EQUIPMENT_ID 1
#define NUM_ITEMS 0x890

struct mode_param
{
    uint32_t req_mode;
    uint32_t peripheral_mask;
    uint32_t pd_mask;
    uint8_t mode_param;
    /* the fields below exist only in 4.9+ kernels; older ones ignore them */
    uint8_t diag_id;
    uint8_t pd_val;
    uint8_t reserved;
    int32_t peripheral;
    int32_t device_mask;
} __attribute__((packed));

static volatile sig_atomic_t stop = 0;

static void on_alarm(int s)
{
    (void)s;
}

static void on_signal(int s)
{
    (void)s;
    stop = 1;
}

static uint16_t crc16(const uint8_t *p, size_t n)
{
    uint16_t c = 0xffff;
    while (n--)
    {
        c ^= *p++;
        for (int i = 0; i < 8; i++)
        {
            c = (c & 1) ? (c >> 1) ^ 0x8408 : c >> 1;
        }
    }
    return c ^ 0xffff;
}

static int send_cmd(int fd, const uint8_t *p, size_t n)
{
    static uint8_t raw[1024];
    static uint8_t out[2100];
    uint32_t type = USER_SPACE_DATA_TYPE;
    uint16_t c = crc16(p, n);
    size_t k = 4;

    memcpy(raw, p, n);
    raw[n] = c & 0xff;
    raw[n + 1] = c >> 8;
    memcpy(out, &type, 4);
    for (size_t i = 0; i < n + 2; i++)
    {
        if (raw[i] == 0x7e || raw[i] == 0x7d)
        {
            out[k++] = 0x7d;
            out[k++] = raw[i] ^ 0x20;
        }
        else
        {
            out[k++] = raw[i];
        }
    }
    out[k++] = 0x7e;
    return write(fd, out, k) < 0 ? -1 : 0;
}

static int write_all(const uint8_t *p, size_t n)
{
    while (n > 0)
    {
        ssize_t w = write(STDOUT_FILENO, p, n);
        if (w < 0 && errno == EINTR && !stop)
        {
            continue;
        }
        if (w <= 0)
        {
            return -1;
        }
        p += w;
        n -= (size_t)w;
    }
    return 0;
}

/* the app closes its end of stdin when it stops or dies */
static int parent_gone(void)
{
    struct pollfd p = {STDIN_FILENO, POLLIN, 0};
    char c;
    if (poll(&p, 1, 0) <= 0)
    {
        return 0;
    }
    return (p.revents & (POLLERR | POLLNVAL)) || read(STDIN_FILENO, &c, 1) <= 0;
}

static void handle(int sig, void (*f)(int))
{
    struct sigaction sa;
    memset(&sa, 0, sizeof sa);
    sa.sa_handler = f;
    sigaction(sig, &sa, NULL);
}

int main(void)
{
    static const int ids[] = {0x477, 0x480, 0x756, 0x886};    /* GPS, GLONASS, BeiDou, Galileo */
    static uint8_t buf[1 << 20];
    uint8_t cmd[16 + (NUM_ITEMS + 7) / 8] = {LOG_CONFIG};
    uint8_t off[8] = {LOG_CONFIG};
    uint32_t h[3] = {3, EQUIPMENT_ID, NUM_ITEMS};
    struct mode_param mp = {MEMORY_DEVICE_MODE, DIAG_CON_APSS | DIAG_CON_MPSS, 0, 0, 0, 0, 0, 0, 1};
    int fd;

    handle(SIGALRM, on_alarm);
    handle(SIGINT, on_signal);
    handle(SIGTERM, on_signal);
    handle(SIGHUP, on_signal);
    signal(SIGPIPE, SIG_IGN);

    fd = open("/dev/diag", O_RDWR | O_CLOEXEC);
    if (fd < 0)
    {
        fprintf(stderr, "cannot open /dev/diag: %s\n", strerror(errno));
        return 1;
    }
    if (ioctl(fd, DIAG_IOCTL_SWITCH_LOGGING, &mp) < 0)
    {
        fprintf(stderr, "cannot switch the diagnostic port to this program: %s\n", strerror(errno));
        return 1;
    }

    memcpy(cmd + 4, h, sizeof h);
    for (size_t i = 0; i < sizeof ids / sizeof ids[0]; i++)
    {
        cmd[16 + ids[i] / 8] |= 1 << (ids[i] % 8);
    }
    if (send_cmd(fd, cmd, sizeof cmd) < 0)
    {
        fprintf(stderr, "cannot select the logs: %s\n", strerror(errno));
        return 1;
    }

    while (!stop && !parent_gone())
    {
        uint32_t type;
        uint32_t count;
        size_t pos = 8;
        ssize_t r;

        alarm(1);
        r = read(fd, buf, sizeof buf);
        alarm(0);
        if (r < 12)
        {
            if (r < 0 && errno != EINTR)
            {
                fprintf(stderr, "read: %s\n", strerror(errno));
                break;
            }
            continue;
        }
        memcpy(&type, buf, 4);
        memcpy(&count, buf + 4, 4);
        if (type != USER_SPACE_DATA_TYPE)
        {
            continue;
        }
        for (uint32_t i = 0; i < count && pos + 4 <= (size_t)r; i++)
        {
            uint32_t len;
            memcpy(&len, buf + pos, 4);
            pos += 4;
            if (len > (size_t)r - pos)
            {
                break;
            }
            if (write_all(buf + pos, len) < 0)
            {
                stop = 1;
                break;
            }
            pos += len;
        }
    }

    send_cmd(fd, off, sizeof off);
    close(fd);
    return 0;
}
