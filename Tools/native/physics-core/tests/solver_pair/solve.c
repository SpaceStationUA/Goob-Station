#define _POSIX_C_SOURCE 200809L
#include <assert.h>
#include <dlfcn.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
typedef struct { void *mem[65]; float f[15]; uint32_t u[13]; } Args;
_Static_assert(sizeof(Args)==632,"ABI");
typedef struct { uint32_t start, end, cap; } Slice;
typedef struct {
    int slices;
    Slice jobs[16];
    Args arg[16];
    size_t size, outputs;
    unsigned char *input, *work, *gold;
} Frame;
typedef struct {
    char *name;
    int (*solve)(Args *);
    int (*trap)(void);
} Image;
static int hot, n, calls, contacts, islands, bodies, two;
static Frame frame[4096];
static void load(char *path) {
    FILE *fp=fopen(path,"rb");
    assert(fp);
    int count;
    while (fread(&count,4,1,fp)) {
        assert(count>0 && count<=16 && n<4096);
        Frame *f=frame+n++;
        f->slices=count;
        calls+=count;
        assert(fread(f->jobs,12,count,fp)==(size_t)count);
        Args args={0};
        assert(fread(args.f,112,1,fp)==1);
        assert(args.u[8] && args.u[9] && !args.u[5]);
        islands+=args.u[8]; bodies+=args.u[9]; contacts+=args.u[10];
        long offset[65]={0};
        int sizes[64]={0};
        for (int i=0;i<64;i++) {
            int bytes;
            assert(fread(&bytes,4,1,fp)==1 && bytes>=-1 && bytes<10000000);
            sizes[i]=bytes;
            if (bytes<0) { offset[i]=-1; continue; }
            offset[i]=f->size;
            f->size+=(bytes+127u)&~63u;
            f->input=realloc(f->input,f->size);
            memset(f->input+offset[i],0xa5,f->size-offset[i]);
            if (bytes) assert(fread(f->input+offset[i],bytes,1,fp)==1);
            if (i==63) for (int b=0;b<bytes;b++) two+=f->input[offset[i]+b]==2;
        }
        size_t len=f->size;
        for (int i=0;i<count;i++) {
            assert(f->jobs[i].cap>0 && f->jobs[i].cap<1000000);
            f->size+=(f->jobs[i].cap*152u+127u)&~63u;
        }
        f->input=realloc(f->input,f->size);
        memset(f->input+len,0xcc,f->size-len);
        f->work=aligned_alloc(64,f->size);
        f->gold=malloc(f->size);
        f->outputs=len;
        memcpy(f->gold,f->input,f->size);
        unsigned char scalar[112];
        assert(fread(scalar,112,1,fp)==1 && !memcmp(scalar,args.f,112));
        for (int i=0;i<64;i++) {
            int bytes;
            assert(fread(&bytes,4,1,fp)==1 && bytes==sizes[i]);
            if (bytes>0) assert(fread(f->gold+offset[i],bytes,1,fp)==1);
        }
        for (int i=0;i<64;i++) if (offset[i]>=0) args.mem[i]=f->work+offset[i];
        for (int i=0;i<count;i++) {
            args.u[6]=f->jobs[i].start;
            args.u[7]=f->jobs[i].end;
            args.u[11]=f->jobs[i].cap;
            args.mem[64]=f->work+len;
            len+=(f->jobs[i].cap*152u+127u)&~63u;
            f->arg[i]=args;
        }
    }
    assert(feof(fp) && n && contacts);
    fclose(fp);
    printf("SOLVER file=%s frames=%d calls=%d islands=%d bodies=%d contacts=%d twoPoints=%d iter=%u/%u\n",
           path,n,calls,islands,bodies,contacts,two,frame[0].arg[0].u[0],frame[0].arg[0].u[1]);
}
static inline void reset(int i) {
    memcpy(frame[i].work,frame[i].input,frame[i].size);
}
static inline void runframe(Image image, Frame *f) {
    for (int j=0;j<f->slices;j++) {
        int rc=image.solve(&f->arg[j]);
        if (image.trap() || rc) {
            fprintf(stderr,"unexpected trap or solver error %s status=%d\n",image.name,rc);
            abort();
        }
    }
}
static void verify(Image img,int baseline) {
    for (int i=0;i<n;i++) {
        Frame *f=frame+i;
        reset(i);
        runframe(img,f);
        if (baseline) memcpy(f->gold+f->outputs,f->work+f->outputs,f->size-f->outputs);
        if (memcmp(f->gold,f->work,f->size)) {
            size_t b=0;while(b<f->size && f->gold[b]==f->work[b]) b++;
            fprintf(stderr,"first diff %zu of %zu: %x/%x ",b,f->size,f->gold[b],f->work[b]);
            fprintf(stderr,"mismatch %s frame=%d\n",img.name,i);
            abort();
        }
    }
    printf("SOLVER_PARITY %s %d calls all bytes including scratch+guards matched\n",img.name,calls);
}
static uint64_t ns(void) {
    struct timespec t;assert(!clock_gettime(CLOCK_THREAD_CPUTIME_ID,&t));
    return (uint64_t)t.tv_sec*1000000000+t.tv_nsec;
}
static double measure(Image img) {
    uint64_t duration=0;
    for (int repeat=0;repeat<2;repeat++) {
        if (hot) {
            for (int i=0;i<n;i++) {
                reset(i);
                uint64_t start=ns();
                runframe(img,frame+i);
                duration+=ns()-start;
            }
            continue;
        }
        for (int i=0;i<n;i++) reset(i);
        uint64_t start=ns();
        for (int i=0;i<n;i++) runframe(img,frame+i);
        duration+=ns()-start;
    }
    return duration/(2.*n);
}
int main(int argc,char **argv) {
    assert(argc>3);setvbuf(stdout,NULL,_IOLBF,0);
    hot=getenv("FRESH")!=NULL;
    load(argv[1]);
    int m=argc-2;
    Image images[m];
    for (int i=0;i<m;i++) {
        char *path=argv[i+2];void *lib=dlopen(path,RTLD_NOW|RTLD_LOCAL);
        if (!lib) {fprintf(stderr,"%s\n",dlerror());abort();}
        int (*enter)(void)=dlsym(lib,"physics_core_thread_enter");
        images[i]=(Image){path,dlsym(lib,"physics_core_solve_islands"),dlsym(lib,"physics_core_last_trap_code")};
        assert(images[i].solve && images[i].trap && enter && !enter());
        verify(images[i],!i);
    }
    for (int i=m-1;i>=0;i--) measure(images[i]);
    for (int r=0;r<2*m*((12+m-1)/m);r++) {
        double cpu[m];
        for (int k=0;k<m;k++) {
            int i=(r+(r/m%2?m-k-1:k))%m;
            cpu[i]=measure(images[i]);
        }
        printf("ROUND %s %d",argv[1],r);
        for (int j=0;j<m;j++) printf(" %.3f",cpu[j]);
        puts("");
    }
    return 0;
}
