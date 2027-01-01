#define _POSIX_C_SOURCE 200809L
#include <assert.h>
#include <dlfcn.h>
#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

typedef struct { float min_x,min_y,max_x,max_y; uint32_t leaf, tag, layer, mask; } Node;
typedef struct {
    Node *nodes;
    uint32_t *entities, *payload, *count;
    float min_x, min_y, max_x, max_y;
    uint32_t layer, mask, entity, mode, n, cap;
} Query;
typedef struct { int code; uint32_t total, *payload; } Answer;
typedef struct { Node *nodes; uint32_t *entities; uint32_t n; } Tree;
typedef struct {
    char *name;
    int (*query)(Query *);
    int (*trap)(void);
} Image;
_Static_assert(sizeof(Query)==72 && sizeof(Node)==32,"ABI");
static uint32_t *out, *expect, count;
static Tree *trees;
static Query *queries;
static Answer *answers;
static int tree_n, n, cap;
static uint32_t next32(FILE *f) {
    uint32_t v;
    assert(fread(&v,4,1,f)==1);
    return v;
}
static void *read_blob(FILE *f, size_t bytes) {
    if (!bytes) return NULL;
    void *p = malloc(bytes);
    assert(p && fread(p,bytes,1,f)==1);
    return p;
}
static void thread_nodes(int enable) {
    for (int k=0;k<tree_n;k++) {
        Tree *tr=trees+k;
        for(int j=tr->n-1;j>=0;j--) {
            Node *n=tr->nodes+j;
            n->tag&=3u;
            if(!enable || (n->tag&1u)) continue;
            assert((uint32_t)j+1<n->leaf && n->leaf<tr->n);
            uint32_t extra=(tr->nodes[j+1].tag>>2)+(tr->nodes[n->leaf].tag>>2)+1;
            assert(j+1u+2u*(tr->nodes[j+1].tag>>2)+1u==n->leaf);
            assert(j+2u*extra<tr->n);
            n->tag|=extra<<2;
        }
        if(enable)assert((tr->nodes[0].tag>>2)*2+1==tr->n);
    }
}
static void load(char *path) {
    FILE *f=fopen(path,"rb");
    assert(f);
    uint32_t modes[3]={0}, overflow=0, nonempty=0, max_nodes=0;
    int id;
    while (fread(&id,4,1,f)) {
        if (id==-1) {
            assert(next32(f)==(uint32_t)tree_n);
            uint32_t nodes=next32(f),ids=next32(f);
            assert(nodes && nodes<5000000 && (ids==0 || ids==(nodes+1)/2));
            trees=realloc(trees,(tree_n+1)*sizeof(Tree));
            trees[tree_n].nodes=read_blob(f,nodes*32);
            trees[tree_n].entities=read_blob(f,ids*4);
            trees[tree_n++].n=nodes;
            if (max_nodes<nodes) max_nodes=nodes;
            continue;
        }
        assert(id>=0 && id<tree_n);
        if (!(n%32768)) {
            queries=realloc(queries,(n+32768)*sizeof(Query));
            answers=realloc(answers,(n+32768)*sizeof(Answer));
        }
        Query *q=queries+n;
        q->nodes=trees[id].nodes;
        q->entities=trees[id].entities;
        assert(fread(&q->min_x,40,1,f)==1);
        assert(q->n==trees[id].n && q->mode<3 && q->cap<5000000);
        modes[q->mode]++;
        if (q->cap>(uint32_t)cap) cap=(int)q->cap;
        Answer *a=answers+n++;
        a->code=next32(f);
        a->total=next32(f);
        assert(a->total<=(q->n+1)/2 && a->code==(a->total>q->cap));
        uint32_t k=a->total<q->cap?a->total:q->cap;
        a->payload=read_blob(f,k*4);
        overflow+=a->code;
        nonempty+=a->total!=0;
    }
    assert(feof(f) && n>0 && modes[1]>0);
    fclose(f);
    printf("WORKLOAD file=%s queries=%d trees=%d maxNodes=%u modes=%u/%u/%u nonempty=%u overflow=%u cap=%d\n",
           path,n,tree_n,max_nodes,modes[0],modes[1],modes[2],nonempty,overflow,cap);
    if (cap<128) cap=128;
    out=malloc((cap+1)*4);
    expect=malloc((cap+1)*4);
    for (int i=0;i<n;i++) {
        queries[i].payload=out;
        queries[i].count=&count;
    }
}
static void check(Image image, Query q, Answer ref, int i) {
    count=UINT32_MAX;
    memset(out,0xff,(q.cap+1)*4);
    int rc=image.query(&q), trap=image.trap();
    uint32_t len=ref.total<q.cap?ref.total:q.cap;
    if (trap || rc!=ref.code || count!=ref.total ||
        (len && memcmp(ref.payload,out,len*4)) || out[len]!=UINT32_MAX || out[q.cap]!=UINT32_MAX) {
        fprintf(stderr,"MISMATCH image=%s index=%d code=%d/%d count=%u/%u cap=%u trap=%d\n",
                image.name,i,rc,ref.code,count,ref.total,q.cap,trap);
        abort();
    }
}
static void validate(Image base, Image img) {
    for (int i=0;i<n;i++) check(img, queries[i], answers[i], i);
    uint32_t extra=0, overflow=0;
    for (int i=0;i<n;i+=379) {
        for (int m=0;m<3;m++) for (int k=0;k<10;k++) {
            Query q=queries[i];
            q.mode=m;
            switch(k) {
                case 0: q.cap=0; break;
                case 1: q.cap=1; q.entity=0; break;
                case 2: q.min_x=q.max_x=q.nodes[0].min_x; q.min_y=q.max_y=q.nodes[0].max_y; break;
                case 3: q.max_y=NAN; break;
                case 4: q.min_x=NAN; break;
                case 5: q.min_y=q.min_x=-0.f; q.max_x=q.max_y=0.f; break;
                case 6: q.entities=NULL; break;
                case 7: q.mask=q.layer=0; break;
                case 8: q.mask=q.layer=UINT32_MAX; q.entity=0; break;
                case 9: q.cap=1; q.min_y=q.min_x=-INFINITY; q.max_y=q.max_x=INFINITY; break;
            }
            q.payload=expect;
            int rc=base.query(&q);
            assert(!base.trap() && rc==(int)(count>q.cap));
            Answer answer={rc,count,expect};
            q.payload=out;
            check(img,q,answer,i);
            extra++; overflow+=rc;
        }
    }
    printf("PARITY %s queries=%d extra=%u extraOverflow=%u status count payload ordering guard ok\n",
           img.name,n,extra,overflow);
}
static uint64_t cpu_ns(void) {
    struct timespec t;
    assert(!clock_gettime(CLOCK_THREAD_CPUTIME_ID,&t));
    return (uint64_t)t.tv_sec*1000000000+t.tv_nsec;
}
static volatile uint64_t sink;
static double run(Image img) {
    uint64_t sum=0;
    uint64_t t=cpu_ns();
    for (int i=0;i<n;i++) {
        int rc=img.query(&queries[i]);
        if (img.trap()!=0 || rc<0) abort();
        sum+=rc+count;
    }
    uint64_t dt=cpu_ns()-t;
    sink=sum;
    return dt/(double)n;
}
int main(int argc,char **argv) {
    assert(argc>=4);
    setvbuf(stdout,NULL,_IOLBF,0);
    load(argv[1]);
    const char *mode=getenv("FILTER_MODE");
    if (mode) printf("FORCE FILTER MODE=%s\n",mode);
    int m=argc-2;
    Image images[m];
    for (int i=0;i<m;i++) {
        char *path=argv[i+2];
        void *lib=dlopen(path,RTLD_NOW|RTLD_LOCAL);
        if (!lib) { fprintf(stderr,"%s\n",dlerror()); abort(); }
        int (*enter)(void)=dlsym(lib,"physics_core_thread_enter");
        images[i]=(Image){path,dlsym(lib,"physics_core_bvh_query_aabb"),dlsym(lib,"physics_core_last_trap_code")};
        assert(images[i].query && images[i].trap && enter && !enter());
        if (mode && !i) {
            for (int j=0;j<n;j++) {
                Query *q=queries+j;
                q->mode=atoi(mode);
                int rc=images[0].query(q);
                assert(!images[0].trap() && rc==(int)(count > q->cap));
                uint32_t len=count<q->cap?count:q->cap;
                free(answers[j].payload);
                answers[j]=(Answer){rc,count,len?malloc(len*4):NULL};
                if (len) memcpy(answers[j].payload,out,len*4);
            }
        }
        validate(images[0],images[i]);
    }
    thread_nodes(1);
    for (int i=0;i<m;i++) validate(images[0],images[i]);
    uint64_t expected=0;
    for (int i=0;i<n;i++) expected+=answers[i].total+answers[i].code;
    for (int j=0;j<2;j++) for (int i=0;i<m;i++) { run(images[i]); assert(sink==expected); }
    int rounds=2*m*((12+m-1)/m);
    for (int r=0;r<rounds;r++) {
        double cpu[m];
        for (int k=0;k<m;k++) {
            int i=(r+(r/m%2?m-k-1:k))%m;
            cpu[i]=run(images[i]); assert(sink==expected);
        }
        printf("ROUND %s %d",argv[1],r);
        for (int j=0;j<m;j++) printf(" %.3f",cpu[j]);
        puts("");
    }
    return 0;
}
